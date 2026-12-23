-- 閱讀狀態、同一本書的不同版本、外部書櫃匯入。在 001、002 之後，以擁有者身分執行一次。
begin;

-- 「作品」：同一本書的紙本、電子書、新舊版都掛在同一個作品底下，閱讀狀態也記在這裡。
create table work (
  id          uuid primary key default gen_random_uuid(),
  owner_id    uuid not null references app_user on delete cascade,
  status      text not null default 'unread' check (status in ('unread', 'reading', 'finished')),
  finished_on date,
  unique (owner_id, id),
  check (finished_on is null or status = 'finished')
);
alter table work enable row level security;
create policy owner_only on work using (owner_id = (select current_user_id())) with check (owner_id = (select current_user_id()));
grant select, insert, update, delete on work to fuguruma_app;

alter table book add column work_id uuid;
insert into work (id, owner_id) select id, owner_id from book;
update book set work_id = id;
alter table book alter column work_id set not null,
  add foreign key (owner_id, work_id) references work (owner_id, id) deferrable initially deferred;
create index on book (work_id);

-- 沒指定作品時自動建立
create function book_default_work() returns trigger language plpgsql as $$
begin
  if new.work_id is null then insert into work (owner_id) values (new.owner_id) returning id into new.work_id; end if;
  return new;
end $$;
create trigger book_default_work before insert on book for each row execute function book_default_work();

-- 作品底下沒有書了就一起清掉
create function work_cleanup() returns trigger language plpgsql as $$
begin
  delete from work w where w.id = old.work_id and not exists (select 1 from book b where b.work_id = w.id);
  return null;
end $$;
create trigger work_cleanup_delete after delete on book for each row execute function work_cleanup();
create trigger work_cleanup_move after update of work_id on book for each row when (old.work_id <> new.work_id) execute function work_cleanup();

-- 匯入來源與對方的編號，重複匯入時才認得出是同一筆
alter table copy add column source text, add column external_id text, add check ((source is null) = (external_id is null));
create unique index copy_external on copy (owner_id, source, external_id) where external_id is not null;

create function status_rank(s text) returns int language sql immutable as $$ select case s when 'finished' then 2 when 'reading' then 1 else 0 end $$;

-- ── 把幾個作品合成一個；閱讀狀態取最前面的進度 ──────────────
create function link_works(ids uuid[]) returns uuid language plpgsql as $$
declare keep work; best work;
begin
  select w.* into keep from work w join book b on b.work_id = w.id where w.id = any (ids) order by b.created_at, w.id limit 1;
  if keep.id is null then return null; end if;
  select * into best from work where id = any (ids) order by status_rank(status) desc, finished_on nulls last limit 1;
  update work set status = best.status, finished_on = best.finished_on where id = keep.id;
  update book set work_id = keep.id where work_id = any (ids) and work_id <> keep.id;
  return keep.id;
end $$;

-- ── 把一本書拆出來，自成一個作品 ────────────────────────────
create function split_book(p_book uuid) returns uuid language plpgsql as $$
declare old work; fresh uuid;
begin
  select w.* into old from work w join book b on b.work_id = w.id where b.id = p_book;
  if old.id is null then return null; end if;
  if (select count(*) from book where work_id = old.id) = 1 then return old.id; end if;
  insert into work (owner_id, status, finished_on) values (old.owner_id, old.status, old.finished_on) returning id into fresh;
  update book set work_id = fresh where id = p_book;
  return fresh;
end $$;

-- ── 找可能是同一本的書。只提出建議，由使用者決定 ─────────────
-- 版本字樣拿掉，但（上）（下）這種集數要留著
create function norm_title(t text) returns text language sql immutable as $$
  select regexp_replace(regexp_replace(lower(t), '[（(【\[〔][^）)】\]〕]*(版|刷|電子書|平裝|精裝|裝幀|紀念|典藏|書衣)[^）)】\]〕]*[）)】\]〕]', '', 'g'),
                        '[[:space:]：:，,、。．.・·！!？?「」『』《》〈〉（）()【】\[\]〔〕—–\-~～"''“”‘’]', '', 'g')
$$;
create function main_title(t text) returns text language sql immutable as $$ select norm_title(split_part(replace(t, ':', '：'), '：', 1)) $$;

create function suggest_links(p_work uuid default null)
returns table ("WorkA" uuid, "TitleA" text, "InfoA" text, "WorkB" uuid, "TitleB" text, "InfoB" text) language sql stable as $$
  with x as materialized (
    select b.work_id, b.title, b.series_no, b.created_at, norm_title(b.title) as full_t, main_title(b.title) as main_t,
      concat_ws('・', (select string_agg(distinct case c.kind when 'ebook' then '電子書' else '紙本' end, '和') from copy c where c.book_id = b.id),
                nullif(pn.name, ''), nullif(b.pub_date, '')) as info,
      array(select coalesce(a.person_id, a.id) from book_author ba join author_name_effective a on a.id = ba.author_name_id where ba.book_id = b.id) as who
    from book b left join publisher_name pn on pn.id = b.publisher_name_id
  )
  select distinct on (least(a.work_id, b.work_id), greatest(a.work_id, b.work_id)) a.work_id, a.title, a.info, b.work_id, b.title, b.info
  from x a join x b on a.main_t = b.main_t and a.work_id <> b.work_id and (a.created_at, a.work_id) < (b.created_at, b.work_id)
  where a.main_t <> ''
    and (a.full_t = b.full_t or a.full_t = a.main_t or b.full_t = b.main_t)
    and (a.series_no is null or b.series_no is null or a.series_no = b.series_no)
    and (a.who && b.who or a.who = '{}' or b.who = '{}')
    and (p_work is null or p_work in (a.work_id, b.work_id))
  limit 100
$$;

-- ── 匯入外部書櫃。可以重複執行：已匯入的只更新閱讀狀態，而且只前進不後退 ──
create function import_books(p_source text, p_platform text, p_items jsonb)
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
          insert into series (owner_id, name) values (me, it ->> 'series') on conflict (owner_id, name) do nothing;
          select id into v_ser from series where name = it ->> 'series';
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

-- ── 搜尋改成一個作品一列，底下列出各版本 ────────────────────
drop function search_books(text, uuid, uuid, uuid, uuid, text, int, int);
create function search_books(
  q text, p_person uuid, p_publisher uuid, p_group uuid, p_series uuid, p_kind text, p_status text, p_limit int, p_offset int)
returns table ("WorkId" uuid, "Status" text, "FinishedOn" text, "Title" text, "Authors" text, "Series" text, "SeriesNo" numeric, "CoverUrl" text,
               "Kinds" text, "Editions" text, "Total" bigint)
language sql stable as $$
  with needle as (select lower(trim(coalesce(q, ''))) as t),
  hit_person as (
    select a.person_id as id from author_name_effective a, needle where a.person_id is not null and t <> '' and position(t in lower(a.name)) > 0
    union select p.id from person p, needle where t <> '' and position(t in lower(p.name)) > 0
  ),
  hit_publisher as (
    select n.publisher_id as id from publisher_name_effective n, needle where n.publisher_id is not null and t <> '' and position(t in lower(n.name)) > 0
    union select p.id from publisher p left join publisher_group g on g.id = p.group_id, needle
      where t <> '' and (position(t in lower(p.name)) > 0 or position(t in lower(g.name)) > 0)
  ),
  hit_work as (
    select distinct b.work_id as id
    from book b
    cross join needle
    left join publisher_name_effective pn on pn.id = b.publisher_name_id
    left join publisher pub on pub.id = pn.publisher_id
    left join series s on s.id = b.series_id
    where (p_publisher is null or pub.id = p_publisher)
      and (p_group  is null or pub.group_id = p_group)
      and (p_series is null or b.series_id = p_series)
      and (p_kind   is null or exists (select 1 from copy c where c.book_id = b.id and c.kind = p_kind))
      and (p_person is null or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                                       where ba.book_id = b.id and a.person_id = p_person))
      and (t = '' or position(t in lower(b.title)) > 0 or position(t in lower(pn.name)) > 0 or position(t in lower(s.name)) > 0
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
    p.total
  from page p
  order by p.series nulls last, p.series_no nulls last, p.title, p.id
$$;

commit;
