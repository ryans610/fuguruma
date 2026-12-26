-- 書名的別名、自己上傳的封面，和群組成員互相開放藏書。在 001 到 007 之後，以擁有者身分執行一次。
-- 要先執行再部署。中間這段時間舊版 API 照常運作。
begin;

-- ── 書名的別名。和標籤一樣跟著作品，所有版本共用 ────────────
create table work_alias (
  owner_id uuid not null,
  work_id  uuid not null,
  name     text not null check (name <> ''),
  primary key (work_id, name),
  foreign key (owner_id, work_id) references work (owner_id, id) on delete cascade deferrable initially deferred
);

-- ── 群組。和 app_user 一樣只由擁有者在資料庫設定，沒有給 API 帳號任何權限 ──
create table user_group (
  id   uuid primary key default gen_random_uuid(),
  name text not null unique
);
create table user_group_member (
  group_id uuid not null references user_group on delete cascade,
  user_id  uuid not null references app_user on delete cascade,
  primary key (group_id, user_id)
);
create index on user_group_member (user_id);

-- ── 要不要開放給群組。null 是沒設定，順序：書 → 系列（取最近的一層）、作者或出版社 → 使用者預設 ──
alter table app_user add column share_default boolean not null default false;
alter table work add column shared boolean;
alter table series add column shared boolean;
create table author_share (
  owner_id       uuid not null references app_user on delete cascade,
  author_name_id uuid not null references author_name on delete cascade,
  shared         boolean not null,
  primary key (owner_id, author_name_id)
);
create table publisher_share (
  owner_id          uuid not null references app_user on delete cascade,
  publisher_name_id uuid not null references publisher_name on delete cascade,
  shared            boolean not null,
  primary key (owner_id, publisher_name_id)
);

-- ── 自己上傳的封面。book.cover_url 指到 /api/covers/，source_url 是上傳前的，移除時換回去 ──
create table book_cover (
  owner_id   uuid not null,
  book_id    uuid primary key,
  type       text not null check (type in ('image/jpeg', 'image/png', 'image/webp')),
  image      bytea not null check (octet_length(image) <= 1048576),
  source_url text,
  foreign key (owner_id, book_id) references book (owner_id, id) on delete cascade
);

do $$
declare t text;
begin
  foreach t in array array['work_alias', 'author_share', 'publisher_share', 'book_cover'] loop
    execute format('alter table %I enable row level security', t);
    execute format('create policy owner_only on %I using (owner_id = (select current_user_id())) with check (owner_id = (select current_user_id()))', t);
    execute format('grant select, insert, update, delete on %I to fuguruma_app', t);
  end loop;
end $$;

-- ── 別人的書只能從這裡的函式讀 ──────────────────────────────
-- RLS 仍然只給自己的資料。security definer 的函式不受 RLS 限制，所以每一個都要自己檢查是同群組而且有開放
create function member_name(p_user uuid) returns text language sql stable security definer set search_path = public, pg_temp as $$
  -- Google 沒有給名稱時存的是信箱，不能給別人看
  select case when display_name = '' or display_name like '%@%' then '群組成員' else display_name end from app_user where id = p_user
$$;

-- 一個人可以在很多個群組。Groups 是和自己共同的群組
create function group_peers() returns table ("Id" uuid, "Name" text, "Groups" text[]) language sql stable security definer set search_path = public, pg_temp as $$
  select o.user_id, member_name(o.user_id), array_agg(g.name order by g.name)
  from user_group_member m join user_group_member o on o.group_id = m.group_id join user_group g on g.id = m.group_id
  where m.user_id = current_user_id() and o.user_id <> m.user_id group by o.user_id order by 2, 1
$$;

/* 這些人的每個作品有沒有開放，以及是哪一層決定的。系列、作者和出版社互相衝突時以不開放為準 */
create function work_sharing(p_owners uuid[], p_work uuid default null)
returns table (work_id uuid, owner_id uuid, shared boolean, source text) language sql stable security definer set search_path = public, pg_temp as $$
  with recursive up as (
    select s.id as series_id, s.parent_id, s.shared, 0 as n from series s where s.owner_id = any (p_owners)
    union all select up.series_id, s.parent_id, s.shared, up.n + 1 from up join series s on s.id = up.parent_id where up.shared is null and up.n < 20
  ),
  -- 設在一個署名上，同一人的其他署名也算。對應要用書主人自己看到的
  author_rule as (
    select r.owner_id, n.id as name_id, bool_and(r.shared) as shared
    from author_share r
    join author_name a on a.id = r.author_name_id
    left join author_name_override ao on ao.owner_id = r.owner_id and ao.author_name_id = a.id
    cross join author_name n
    left join author_name_override no on no.owner_id = r.owner_id and no.author_name_id = n.id
    where r.owner_id = any (p_owners) and (n.id = a.id or coalesce(no.person_id, n.person_id) = coalesce(ao.person_id, a.person_id))
    group by r.owner_id, n.id
  ),
  publisher_rule as (
    select r.owner_id, n.id as name_id, bool_and(r.shared) as shared
    from publisher_share r
    join publisher_name a on a.id = r.publisher_name_id
    left join publisher_name_override ao on ao.owner_id = r.owner_id and ao.publisher_name_id = a.id
    cross join publisher_name n
    left join publisher_name_override no on no.owner_id = r.owner_id and no.publisher_name_id = n.id
    where r.owner_id = any (p_owners) and (n.id = a.id or coalesce(no.publisher_id, n.publisher_id) = coalesce(ao.publisher_id, a.publisher_id))
    group by r.owner_id, n.id
  ),
  rule as (
    select x.work_id, bool_and(x.shared) as shared from (
      select b.work_id, up.shared from book b join up on up.series_id = b.series_id where b.owner_id = any (p_owners) and up.shared is not null
      union all
      select b.work_id, r.shared from book b join book_author ba on ba.book_id = b.id and ba.role <> '推薦人'
        join author_rule r on r.name_id = ba.author_name_id and r.owner_id = b.owner_id
      union all
      select b.work_id, r.shared from book b join publisher_rule r on r.name_id = b.publisher_name_id and r.owner_id = b.owner_id) x
    group by x.work_id
  )
  select w.id, w.owner_id, coalesce(w.shared, rule.shared, u.share_default),
    case when w.shared is not null then 'book' when rule.shared is not null then 'rule' else 'default' end
  from work w join app_user u on u.id = w.owner_id left join rule on rule.work_id = w.id
  where w.owner_id = any (p_owners) and (p_work is null or w.id = p_work)
$$;

create function shared_works() returns table (work_id uuid, owner_id uuid) language sql stable security definer set search_path = public, pg_temp as $$
  select s.work_id, s.owner_id from work_sharing(array(select "Id" from group_peers())) s where s.shared
$$;

create function my_sharing(p_work uuid) returns table (shared boolean, source text) language sql stable security definer set search_path = public, pg_temp as $$
  select s.shared, s.source from work_sharing(array[current_user_id()], p_work) s
$$;

-- API 帳號只能改自己的預設，不能改別人的
create function set_share_default(p_shared boolean) returns void language sql security definer set search_path = public, pg_temp as $$
  update app_user set share_default = p_shared where id = current_user_id()
$$;

create function shared_owners(p_isbn bigint) returns setof text language sql stable security definer set search_path = public, pg_temp as $$
  select distinct member_name(v.owner_id) from shared_works() v join book b on b.work_id = v.work_id where b.isbn = p_isbn order by 1
$$;

-- 自己的，或群組成員開放的書的封面
create function cover_image(p_book uuid) returns table ("Type" text, "Image" bytea) language sql stable security definer set search_path = public, pg_temp as $$
  select c.type, c.image from book_cover c join book b on b.id = c.book_id
  where c.book_id = p_book and (c.owner_id = current_user_id() or (c.owner_id in (select "Id" from group_peers())
    and exists (select 1 from work_sharing(array[c.owner_id], b.work_id) s where s.shared)))
$$;

-- 最近一層有設定的系列
create function series_shared(p_series uuid) returns boolean language sql stable as $$
  with recursive up as (
    select s.parent_id, s.shared, 0 as n from series s where s.id = p_series
    union all select s.parent_id, s.shared, up.n + 1 from up join series s on s.id = up.parent_id where up.shared is null and up.n < 20)
  select shared from up where shared is not null
$$;

-- ── 連結和拆開版本時，一起處理別名和開放設定 ────────────────
create or replace function link_works(ids uuid[]) returns uuid language plpgsql as $$
declare keep work; best work; v_shared boolean;
begin
  select w.* into keep from work w join book b on b.work_id = w.id where w.id = any (ids) order by b.created_at, w.id limit 1;
  if keep.id is null then return null; end if;
  select * into best from work where id = any (ids) order by status_rank(status) desc, finished_on nulls last limit 1;
  -- 都沒設定就維持沒設定，否則只要有一個不開放就不開放
  select case when count(w.shared) > 0 then bool_and((select m.shared from my_sharing(w.id) m)) end into v_shared from work w where w.id = any (ids);
  update work set status = best.status, finished_on = best.finished_on, shared = v_shared where id = keep.id;
  insert into work_tag (owner_id, work_id, name) select distinct t.owner_id, keep.id, t.name from work_tag t where t.work_id = any (ids) on conflict do nothing;
  insert into work_alias (owner_id, work_id, name) select distinct t.owner_id, keep.id, t.name from work_alias t where t.work_id = any (ids) on conflict do nothing;
  update book set work_id = keep.id where work_id = any (ids) and work_id <> keep.id;
  return keep.id;
end $$;

create or replace function split_book(p_book uuid) returns uuid language plpgsql as $$
declare old work; fresh uuid;
begin
  select w.* into old from work w join book b on b.work_id = w.id where b.id = p_book;
  if old.id is null then return null; end if;
  if (select count(*) from book where work_id = old.id) = 1 then return old.id; end if;
  insert into work (owner_id, status, finished_on, shared) values (old.owner_id, old.status, old.finished_on, old.shared) returning id into fresh;
  insert into work_tag (owner_id, work_id, name) select t.owner_id, fresh, t.name from work_tag t where t.work_id = old.id;
  insert into work_alias (owner_id, work_id, name) select t.owner_id, fresh, t.name from work_alias t where t.work_id = old.id;
  update book set work_id = fresh where id = p_book;
  return fresh;
end $$;

-- ── 合併系列：加上開放設定 ──────────────────────────────────
create or replace function merge_series(ids uuid[], p_name text) returns uuid language plpgsql as $$
declare v_main uuid; v_plain uuid; gone_main uuid[]; gone_plain uuid[]; gone uuid[]; top uuid; has_plain boolean; s_main boolean; s_plain boolean; v_default boolean;
begin
  has_plain := exists (select 1 from series where id = any (ids) and not is_main);
  select id into v_main from series where name = p_name and is_main;
  select id into v_plain from series where name = p_name and not is_main;
  select array_agg(id order by array_position(ids, id)) into gone_main from series where id = any (ids) and is_main and id is distinct from v_main;
  select array_agg(id order by array_position(ids, id)) into gone_plain from series where id = any (ids) and not is_main and id is distinct from v_plain;
  gone := coalesce(gone_main, '{}') || coalesce(gone_plain, '{}');
  if gone = '{}' then return null; end if;

  -- 開放設定：都沒設定就維持沒設定，否則只要有一個不開放就不開放，合併後才不會多開放了什麼
  select share_default into v_default from app_user where id = current_user_id();
  select case when count(x) > 0 then bool_and(coalesce(x, v_default)) end into s_main from (select series_shared(id) as x from series where id = any (gone_main) or id = v_main) t;
  select case when count(x) > 0 then bool_and(coalesce(x, v_default)) end into s_plain from (select series_shared(id) as x from series where id = any (gone_plain) or id = v_plain) t;

  if gone_main is not null then
    if v_main is null then
      insert into series (owner_id, name, parent_id, is_main) select owner_id, p_name, parent_id, true from series where id = gone_main[1] returning id into v_main;
    end if;
    -- 上層有被合併的，就接到其中最上面那個原本的位置，才不會繞成一圈
    with recursive up as (
      select s.id, s.parent_id, 0 as n from series s where s.id = v_main
      union all select s.id, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 100)
    select up.parent_id into top from up where up.id = any (gone_main) order by up.n desc limit 1;
    if found then update series set parent_id = top where id = v_main; end if;
    update series set parent_id = v_main where parent_id = any (gone_main) and id <> v_main and id <> all (gone);
  end if;
  if gone_plain is not null then
    if v_plain is null then
      insert into series (owner_id, name, parent_id) select owner_id, p_name, coalesce(v_main, parent_id) from series where id = gone_plain[1] returning id into v_plain;
    end if;
    update book set series_id = v_plain where series_id = any (gone_plain);
  end if;
  update series set parent_id = v_main where id = v_plain and v_main is not null
    and (parent_id is null or (has_plain and exists (select 1 from series where id = any (ids) and is_main)));

  if gone_main is not null then update series set shared = s_main where id = v_main; end if;
  if gone_plain is not null then update series set shared = s_plain where id = v_plain; end if;

  update series_alias set series_id = case when has_plain then v_plain else v_main end where series_id = any (gone);
  -- 還有同名的系列在用的名稱，不算舊名稱
  insert into series_alias (owner_id, name, series_id)
    select distinct s.owner_id, s.name, case when has_plain then v_plain else v_main end from series s
    where s.id = any (gone) and not exists (select 1 from series o where o.name = s.name and not o.is_main and o.id <> all (gone))
    on conflict do nothing;
  delete from series where id = any (gone);
  -- 底下沒有系列的主系列就不留著
  loop
    delete from series s where s.is_main and not exists (select 1 from series c where c.parent_id = s.id);
    exit when not found;
  end loop;
  return case when has_plain then v_plain else v_main end;
end $$;

-- ── 自己的書：加上別名和開放設定 ────────────────────────────
create or replace function work_detail(p_work uuid) returns text language sql stable as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on,
    'tags', (select coalesce(jsonb_agg(g.name order by g.name), '[]') from work_tag g where g.work_id = w.id), 'aliases', (select coalesce(jsonb_agg(n.name order by n.name), '[]') from work_alias n where n.work_id = w.id), 'share', (select jsonb_build_object('setting', w.shared, 'shared', m.shared, 'source', m.source) from my_sharing(w.id) m), 'editions',
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date, 'coverUrl', b.cover_url, 'note', b.note,
        'seriesNo', b.series_no,
        'series', (with recursive up as (
                     select s.name, s.parent_id, 0 as n from series s where s.id = b.series_id
                     union all select s.name, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 20)
                   select coalesce(jsonb_agg(up.name order by up.n desc), '[]') from up),
        'authors', (select coalesce(jsonb_agg(jsonb_build_object('name', a.name, 'role', ba.role, 'canonical', p.name) order by ba.position), '[]')
                    from book_author ba join author_name_effective a on a.id = ba.author_name_id left join person p on p.id = a.person_id where ba.book_id = b.id),
        'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note) order by c.created_at, c.id), '[]')
                   from copy c where c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from work w where w.id = p_work
$$;

create or replace function search_books(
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
           or exists (select 1 from copy c where c.book_id = b.id and position(t in lower(c.note)) > 0)
           or exists (select 1 from work_alias n where n.work_id = b.work_id and position(t in lower(n.name)) > 0)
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
    (select b.cover_url from book b where b.work_id = p.id and b.cover_url is not null order by b.cover_url like '/api/covers/%' desc, b.created_at, b.id limit 1),
    (select string_agg(distinct c.kind, ',' order by c.kind) from book b join copy c on c.book_id = b.id where b.work_id = p.id),
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date,
              'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
              'copies', (select coalesce(jsonb_agg(jsonb_build_object('kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note) order by c.created_at, c.id), '[]')
                         from copy c where c.book_id = b.id)) order by b.created_at, b.id)
       from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
       left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
       where b.work_id = p.id)::text,
    p.total, array(select g.name from work_tag g where g.work_id = p.id order by g.name)
  from page p
  order by p.series nulls last, p.series_no nulls last, p.title, p.id
$$;

-- ── 別人開放的書。內容和上面兩個相同，差別只在看得到哪些作品 ──
-- 這裡沒有 RLS 自動補上 owner_id，copy 要自己寫，不然用不到索引，幾千本時要一兩秒
create function shared_work_detail(p_work uuid) returns text language sql stable security definer set search_path = public, pg_temp as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on,
    'tags', (select coalesce(jsonb_agg(g.name order by g.name), '[]') from work_tag g where g.work_id = w.id), 'aliases', (select coalesce(jsonb_agg(n.name order by n.name), '[]') from work_alias n where n.work_id = w.id), 'owner', jsonb_build_object('id', v.owner_id, 'name', member_name(v.owner_id)), 'editions',
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date, 'coverUrl', b.cover_url, 'note', b.note,
        'seriesNo', b.series_no,
        'series', (with recursive up as (
                     select s.name, s.parent_id, 0 as n from series s where s.id = b.series_id
                     union all select s.name, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 20)
                   select coalesce(jsonb_agg(up.name order by up.n desc), '[]') from up),
        'authors', (select coalesce(jsonb_agg(jsonb_build_object('name', a.name, 'role', ba.role, 'canonical', p.name) order by ba.position), '[]')
                    from book_author ba join author_name_effective a on a.id = ba.author_name_id left join person p on p.id = a.person_id where ba.book_id = b.id),
        'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note) order by c.created_at, c.id), '[]')
                   from copy c where c.owner_id = b.owner_id and c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from shared_works() v join work w on w.id = v.work_id where w.id = p_work
$$;

create function search_shared_books(
  q text, p_owner uuid, p_person uuid, p_publisher uuid, p_group uuid, p_kind text, p_status text, p_tag text, p_limit int, p_offset int)
returns table ("WorkId" uuid, "Status" text, "FinishedOn" text, "Title" text, "Authors" text, "Series" text, "SeriesNo" numeric, "CoverUrl" text,
               "Kinds" text, "Editions" text, "Total" bigint, "Tags" text[], "OwnerId" uuid, "OwnerName" text)
language sql stable security definer set search_path = public, pg_temp as $$
  with recursive needle as (select lower(trim(coalesce(q, ''))) as t),
  visible as materialized (select v.work_id, v.owner_id from shared_works() v where p_owner is null or v.owner_id = p_owner),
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
    select distinct b.work_id as id, v.owner_id
    from visible v join book b on b.work_id = v.work_id
    cross join needle
    left join publisher_name_effective pn on pn.id = b.publisher_name_id
    left join publisher pub on pub.id = pn.publisher_id
    where (p_publisher is null or pub.id = p_publisher)
      and (p_group  is null or pub.group_id = p_group)
      and (p_kind   is null or exists (select 1 from copy c where c.owner_id = b.owner_id and c.book_id = b.id and c.kind = p_kind))
      and (p_tag    is null or exists (select 1 from work_tag g where g.work_id = b.work_id and g.name = p_tag))
      and (p_person is null or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                                       where ba.book_id = b.id and a.person_id = p_person))
      and (t = '' or position(t in lower(b.title)) > 0 or position(t in lower(pn.name)) > 0 or b.series_id in (select id from hit_series)
           or exists (select 1 from work_tag g where g.work_id = b.work_id and position(t in lower(g.name)) > 0)
           or exists (select 1 from copy c where c.owner_id = b.owner_id and c.book_id = b.id and position(t in lower(c.note)) > 0)
           or exists (select 1 from work_alias n where n.work_id = b.work_id and position(t in lower(n.name)) > 0)
           or b.isbn::text = replace(t, '-', '')
           or pn.publisher_id in (select id from hit_publisher)
           or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                      where ba.book_id = b.id and (position(t in lower(a.name)) > 0 or a.person_id in (select id from hit_person))))
  ),
  page as (
    -- 代表版本：優先用有填系列的，其次是最早建檔的
    select w.id, w.status, w.finished_on, r.*, h.owner_id, count(*) over () as total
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
    (select b.cover_url from book b where b.work_id = p.id and b.cover_url is not null order by b.cover_url like '/api/covers/%' desc, b.created_at, b.id limit 1),
    (select string_agg(distinct c.kind, ',' order by c.kind) from book b join copy c on c.owner_id = b.owner_id and c.book_id = b.id where b.work_id = p.id),
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date,
              'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
              'copies', (select coalesce(jsonb_agg(jsonb_build_object('kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note) order by c.created_at, c.id), '[]')
                         from copy c where c.owner_id = b.owner_id and c.book_id = b.id)) order by b.created_at, b.id)
       from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
       left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
       where b.work_id = p.id)::text,
    p.total, array(select g.name from work_tag g where g.work_id = p.id order by g.name), p.owner_id, member_name(p.owner_id)
  from page p
  order by p.series nulls last, p.series_no nulls last, p.title, p.id
$$;

-- 函式預設誰都能執行，這些要收回來，只給 API 需要的
revoke execute on function member_name(uuid), group_peers(), work_sharing(uuid[], uuid), shared_works(), my_sharing(uuid), set_share_default(boolean),
  shared_owners(bigint), cover_image(uuid), shared_work_detail(uuid), search_shared_books(text, uuid, uuid, uuid, uuid, text, text, text, int, int) from public;
grant execute on function group_peers(), my_sharing(uuid), set_share_default(boolean), shared_owners(bigint), cover_image(uuid), shared_work_detail(uuid),
  search_shared_books(text, uuid, uuid, uuid, uuid, text, text, text, int, int) to fuguruma_app;

commit;
