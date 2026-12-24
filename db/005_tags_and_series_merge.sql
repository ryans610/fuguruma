-- 合併系列、自訂標籤。在 001 到 004 之後，以擁有者身分執行一次。
-- 舊版 API 在這份檔案執行後仍可正常運作，所以要先執行再部署。
begin;

-- ── 合併掉的系列名稱。之後匯入或新增時遇到舊名稱，會歸到合併後的系列 ──
create table series_alias (
  owner_id  uuid not null references app_user on delete cascade,
  name      text not null,
  series_id uuid not null,
  primary key (owner_id, name),
  foreign key (owner_id, series_id) references series (owner_id, id) on delete cascade deferrable initially deferred
);
create index on series_alias (series_id);

-- ── 標籤跟著作品走，同一本書的各版本共用。沒有書使用的標籤就不存在 ──
create table work_tag (
  owner_id uuid not null,
  work_id  uuid not null,
  name     text not null check (name <> ''),
  primary key (work_id, name),
  foreign key (owner_id, work_id) references work (owner_id, id) on delete cascade deferrable initially deferred
);
create index on work_tag (owner_id, name);

do $$
declare t text;
begin
  foreach t in array array['series_alias', 'work_tag'] loop
    execute format('alter table %I enable row level security', t);
    execute format('create policy owner_only on %I using (owner_id = (select current_user_id())) with check (owner_id = (select current_user_id()))', t);
    execute format('grant select, insert, update, delete on %I to fuguruma_app', t);
  end loop;
end $$;

-- 名稱被正式的系列用掉時，就不再是別人的舊名稱
create function series_name_taken() returns trigger language plpgsql as $$
begin
  delete from series_alias where owner_id = new.owner_id and name = new.name;
  return null;
end $$;
create trigger series_name_taken after insert or update of name on series for each row execute function series_name_taken();

-- ── 合併系列：書和底下的系列都移過去，原本的刪掉。沒有 p_name 這個系列就建立 ──
create function merge_series(ids uuid[], p_name text) returns uuid language plpgsql as $$
declare target uuid; gone uuid[]; top uuid;
begin
  select id into target from series where name = p_name;
  select array_agg(id order by array_position(ids, id)) into gone from series where id = any (ids) and id is distinct from target;
  if gone is null then return null; end if;
  if target is null then
    insert into series (owner_id, name, parent_id) select owner_id, p_name, parent_id from series where id = gone[1] returning id into target;
  end if;
  -- 上層有被合併的，就接到其中最上面那個原本的位置，才不會繞成一圈
  with recursive up as (
    select s.id, s.parent_id, 0 as n from series s where s.id = target
    union all select s.id, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 100)
  select up.parent_id into top from up where up.id = any (gone) order by up.n desc limit 1;
  if found then update series set parent_id = top where id = target; end if;
  update series set parent_id = target where parent_id = any (gone) and id <> target and id <> all (gone);
  update book set series_id = target where series_id = any (gone);
  update series_alias set series_id = target where series_id = any (gone);
  insert into series_alias (owner_id, name, series_id) select owner_id, name, target from series where id = any (gone);
  delete from series where id = any (gone);
  return target;
end $$;

drop function list_series();
create function list_series() returns table ("Id" uuid, "Name" text, "ParentId" uuid, "Count" bigint, "Own" bigint, "Aliases" text[]) language sql stable as $$
  with recursive t as (
    select s.id as root, s.id from series s
    union select t.root, s.id from series s join t on s.parent_id = t.id)
  select r.id, r.name, r.parent_id, count(distinct b.work_id), count(distinct b.work_id) filter (where b.series_id = r.id),
    array(select a.name from series_alias a where a.series_id = r.id order by a.name)
  from series r join t on t.root = r.id left join book b on b.series_id = t.id
  group by r.id order by r.name
$$;

-- ── 連結版本時標籤合在一起，拆開後各留一份 ──────────────────
create or replace function link_works(ids uuid[]) returns uuid language plpgsql as $$
declare keep work; best work;
begin
  select w.* into keep from work w join book b on b.work_id = w.id where w.id = any (ids) order by b.created_at, w.id limit 1;
  if keep.id is null then return null; end if;
  select * into best from work where id = any (ids) order by status_rank(status) desc, finished_on nulls last limit 1;
  update work set status = best.status, finished_on = best.finished_on where id = keep.id;
  insert into work_tag (owner_id, work_id, name) select distinct t.owner_id, keep.id, t.name from work_tag t where t.work_id = any (ids) on conflict do nothing;
  update book set work_id = keep.id where work_id = any (ids) and work_id <> keep.id;
  return keep.id;
end $$;

create or replace function split_book(p_book uuid) returns uuid language plpgsql as $$
declare old work; fresh uuid;
begin
  select w.* into old from work w join book b on b.work_id = w.id where b.id = p_book;
  if old.id is null then return null; end if;
  if (select count(*) from book where work_id = old.id) = 1 then return old.id; end if;
  insert into work (owner_id, status, finished_on) values (old.owner_id, old.status, old.finished_on) returning id into fresh;
  insert into work_tag (owner_id, work_id, name) select t.owner_id, fresh, t.name from work_tag t where t.work_id = old.id;
  update book set work_id = fresh where id = p_book;
  return fresh;
end $$;

-- ── 匯入：認得合併掉的系列名稱 ──────────────────────────────
create or replace function import_books(p_source text, p_platform text, p_items jsonb)
returns table ("Added" int, "Attached" int, "Updated" int, "Unchanged" int) language plpgsql as $$
declare
  me uuid := current_user_id(); it jsonb; au jsonb; v_book uuid; v_work uuid; v_pub uuid; v_ser uuid; v_name uuid; v_isbn bigint; v_status text; v_done date; pos int; changed boolean;
begin
  "Added" := 0; "Attached" := 0; "Updated" := 0; "Unchanged" := 0;
  for it in select * from jsonb_array_elements(p_items) loop
    v_isbn := (it ->> 'isbn')::bigint;
    v_status := it ->> 'status';
    v_done := case when v_status = 'finished' then (it ->> 'finishedOn')::date end;
    v_book := null;
    select c.book_id into v_book from copy c where c.source = p_source and c.external_id = it ->> 'externalId';

    if v_book is not null then changed := false;
    else
      changed := true;
      if v_isbn is not null then select id into v_book from book where isbn = v_isbn; end if;
      if v_book is not null then "Attached" := "Attached" + 1;
      else
        v_pub := null; v_ser := null;
        if coalesce(it ->> 'publisher', '') <> '' then
          insert into publisher_name (name) values (it ->> 'publisher') on conflict (name) do nothing;
          select id into v_pub from publisher_name where name = it ->> 'publisher';
        end if;
        if coalesce(it ->> 'series', '') <> '' then
          select a.series_id into v_ser from series_alias a where a.name = it ->> 'series';
          if v_ser is null then
            insert into series (owner_id, name) values (me, it ->> 'series') on conflict (owner_id, name) do nothing;
            select id into v_ser from series where name = it ->> 'series';
          end if;
        end if;
        insert into book (owner_id, isbn, title, publisher_name_id, series_id, pub_date, cover_url)
          values (me, v_isbn, it ->> 'title', v_pub, v_ser, coalesce(it ->> 'pubDate', ''), it ->> 'coverUrl') returning id into v_book;
        pos := 0;
        for au in select * from jsonb_array_elements(coalesce(it -> 'authors', '[]')) loop
          insert into author_name (name) values (au ->> 'name') on conflict (name) do nothing;
          select id into v_name from author_name where name = au ->> 'name';
          insert into book_author (owner_id, book_id, author_name_id, role, position) values (me, v_book, v_name, au ->> 'role', pos) on conflict do nothing;
          pos := pos + 1;
        end loop;
        "Added" := "Added" + 1;
      end if;
      insert into copy (owner_id, book_id, kind, platform, source, external_id) values (me, v_book, 'ebook', p_platform, p_source, it ->> 'externalId');
    end if;

    select work_id into v_work from book where id = v_book;
    update work set status = v_status, finished_on = v_done where id = v_work and status_rank(v_status) > status_rank(status);
    if not changed then
      if found then "Updated" := "Updated" + 1; else "Unchanged" := "Unchanged" + 1; end if;
    end if;
  end loop;
  return next;
end $$;

-- ── 詳細資料：加上標籤和持有版本的編號 ──────────────────────
create or replace function work_detail(p_work uuid) returns text language sql stable as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on,
    'tags', (select coalesce(jsonb_agg(g.name order by g.name), '[]') from work_tag g where g.work_id = w.id), 'editions',
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date, 'coverUrl', b.cover_url, 'note', b.note,
        'seriesNo', b.series_no,
        'series', (with recursive up as (
                     select s.name, s.parent_id, 0 as n from series s where s.id = b.series_id
                     union all select s.name, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 20)
                   select coalesce(jsonb_agg(up.name order by up.n desc), '[]') from up),
        'authors', (select coalesce(jsonb_agg(jsonb_build_object('name', a.name, 'role', ba.role, 'canonical', p.name) order by ba.position), '[]')
                    from book_author ba join author_name_effective a on a.id = ba.author_name_id left join person p on p.id = a.person_id where ba.book_id = b.id),
        'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'kind', c.kind, 'platform', c.platform, 'location', c.location) order by c.created_at, c.id), '[]')
                   from copy c where c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from work w where w.id = p_work
$$;

-- ── 搜尋：加上標籤和合併掉的系列名稱 ────────────────────────
drop function search_books(text, uuid, uuid, uuid, uuid, text, text, int, int, boolean);
create function search_books(
  q text, p_person uuid, p_publisher uuid, p_group uuid, p_series uuid, p_kind text, p_status text, p_limit int, p_offset int,
  p_direct boolean default false, p_tag text default null)
returns table ("WorkId" uuid, "Status" text, "FinishedOn" text, "Title" text, "Authors" text, "Series" text, "SeriesNo" numeric, "CoverUrl" text,
               "Kinds" text, "Editions" text, "Total" bigint, "Tags" text[])
language sql stable as $$
  with recursive needle as (select lower(trim(coalesce(q, ''))) as t),
  hit_person as (
    select a.person_id as id from author_name_effective a, needle where a.person_id is not null and t <> '' and position(t in lower(a.name)) > 0
    union select p.id from person p, needle where t <> '' and position(t in lower(p.name)) > 0
  ),
  hit_publisher as (
    select n.publisher_id as id from publisher_name_effective n, needle where n.publisher_id is not null and t <> '' and position(t in lower(n.name)) > 0
    union select p.id from publisher p left join publisher_group g on g.id = p.group_id, needle
      where t <> '' and (position(t in lower(p.name)) > 0 or position(t in lower(g.name)) > 0)
  ),
  -- 找到上層系列，就連同底下所有系列的書
  hit_series as (
    select s.id from series s, needle where t <> '' and (position(t in lower(s.name)) > 0
      or exists (select 1 from series_alias a where a.series_id = s.id and position(t in lower(a.name)) > 0))
    union select c.id from series c join hit_series h on c.parent_id = h.id
  ),
  hit_work as (
    select distinct b.work_id as id
    from book b
    cross join needle
    left join publisher_name_effective pn on pn.id = b.publisher_name_id
    left join publisher pub on pub.id = pn.publisher_id
    where (p_publisher is null or pub.id = p_publisher)
      and (p_group  is null or pub.group_id = p_group)
      and (p_series is null or b.series_id = p_series or (not p_direct and b.series_id in (select series_below(p_series))))
      and (p_kind   is null or exists (select 1 from copy c where c.book_id = b.id and c.kind = p_kind))
      and (p_tag    is null or exists (select 1 from work_tag g where g.work_id = b.work_id and g.name = p_tag))
      and (p_person is null or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                                       where ba.book_id = b.id and a.person_id = p_person))
      and (t = '' or position(t in lower(b.title)) > 0 or position(t in lower(pn.name)) > 0 or b.series_id in (select id from hit_series)
           or exists (select 1 from work_tag g where g.work_id = b.work_id and position(t in lower(g.name)) > 0)
           or b.isbn::text = replace(t, '-', '')
           or pn.publisher_id in (select id from hit_publisher)
           or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                      where ba.book_id = b.id and (position(t in lower(a.name)) > 0 or a.person_id in (select id from hit_person))))
  ),
  page as (
    -- 代表版本：優先用有填系列的，其次是最早建檔的
    select w.id, w.status, w.finished_on, r.*, count(*) over () as total
    from work w join hit_work h on h.id = w.id
    cross join lateral (
      select b.id as book_id, b.title, b.series_no, s.name as series
      from book b left join series s on s.id = b.series_id where b.work_id = w.id
      order by b.series_id is null, b.created_at, b.id limit 1) r
    where p_status is null or w.status = p_status
    order by r.series nulls last, r.series_no nulls last, r.title, w.id
    limit least(greatest(p_limit, 1), 200) offset greatest(p_offset, 0)
  )
  select p.id, p.status, p.finished_on::text, p.title,
    (select string_agg(a.name || case when ba.role in ('', '著') then '' else '（' || ba.role || '）' end, '、' order by ba.position)
       from book_author ba join author_name a on a.id = ba.author_name_id where ba.book_id = p.book_id),
    p.series, p.series_no,
    (select b.cover_url from book b where b.work_id = p.id and b.cover_url is not null order by b.created_at, b.id limit 1),
    (select string_agg(distinct c.kind, ',' order by c.kind) from book b join copy c on c.book_id = b.id where b.work_id = p.id),
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date,
              'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
              'copies', (select coalesce(jsonb_agg(jsonb_build_object('kind', c.kind, 'platform', c.platform, 'location', c.location) order by c.created_at, c.id), '[]')
                         from copy c where c.book_id = b.id)) order by b.created_at, b.id)
       from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
       left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
       where b.work_id = p.id)::text,
    p.total, array(select g.name from work_tag g where g.work_id = p.id order by g.name)
  from page p
  order by p.series nulls last, p.series_no nulls last, p.title, p.id
$$;

commit;
