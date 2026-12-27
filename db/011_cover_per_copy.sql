-- 封面跟著每一本走。同一個 ISBN 可能有外觀不同的兩本（紀念版、改版換封面），所以 copy 可以有自己的封面，沒有就用 book 的。
-- 清單只放得下一張，用哪一張可以指定。
-- 只多了有預設值的欄位和新的表，舊版 API 照常運作。以擁有者身分執行一次，要先執行再部署。
begin;

alter table copy add column cover_url text, add column main_cover boolean not null default false, add unique (owner_id, id);
alter table book add column main_cover boolean not null default false;

-- 這一本自己的封面。copy.cover_url 指到 /api/covers/
create table copy_cover (
  owner_id uuid not null,
  copy_id  uuid primary key,
  type     text not null check (type in ('image/jpeg', 'image/png', 'image/webp')),
  image    bytea not null check (octet_length(image) <= 1048576),
  foreign key (owner_id, copy_id) references copy (owner_id, id) on delete cascade
);
alter table copy_cover enable row level security;
create policy owner_only on copy_cover using (owner_id = (select current_user_id())) with check (owner_id = (select current_user_id()));
grant select, insert, update, delete on copy_cover to fuguruma_app;

-- 清單上用的封面：指定的，其次是最早建檔、有封面的版本，最後才是某一本自己的。
-- 以前上傳的優先，結果幫紀念版換封面，整本書的封面都跟著變
create function work_cover(p_work uuid) returns text language sql stable as $$
  select x.url from (
    select b.cover_url as url, b.main_cover as main, 0 as own, b.created_at, b.id from book b where b.work_id = p_work
    union all select c.cover_url, c.main_cover, 1, c.created_at, c.id from book b join copy c on c.owner_id = b.owner_id and c.book_id = b.id where b.work_id = p_work) x
  where x.url is not null order by x.main desc, x.own, x.created_at, x.id limit 1
$$;

-- p_book 是書或某一本的 id
create or replace function cover_image(p_book uuid) returns table ("Type" text, "Image" bytea) language sql stable security definer set search_path = public, pg_temp as $$
  select c.type, c.image from (
    select i.owner_id, i.type, i.image, b.work_id from book_cover i join book b on b.id = i.book_id where i.book_id = p_book
    union all select i.owner_id, i.type, i.image, b.work_id from copy_cover i join copy k on k.id = i.copy_id join book b on b.id = k.book_id where i.copy_id = p_book) c
  where c.owner_id = current_user_id() or (c.owner_id in (select "Id" from group_peers())
    and exists (select 1 from work_sharing(array[c.owner_id], c.work_id) s where s.shared))
$$;

-- ── 以下內容和 008、010 相同，只多了封面 ──
create or replace function work_detail(p_work uuid) returns text language sql stable as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on, 'coverUrl', work_cover(w.id),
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
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note, 'coverUrl', c.cover_url) order by c.created_at, c.id), '[]')
                   from copy c where c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from work w where w.id = p_work
$$;

create or replace function shared_work_detail(p_work uuid) returns text language sql stable security definer set search_path = public, pg_temp as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on, 'coverUrl', work_cover(w.id),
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
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'kind', c.kind, 'platform', c.platform, 'location', c.location, 'note', c.note, 'coverUrl', c.cover_url) order by c.created_at, c.id), '[]')
                   from copy c where c.owner_id = b.owner_id and c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from shared_works() v join work w on w.id = v.work_id where w.id = p_work
$$;

create or replace function search_books(
  q text, p_person uuid, p_publisher uuid, p_group uuid, p_series uuid, p_kind text, p_status text, p_limit int, p_offset int,
  p_direct boolean default false, p_tag text default null, p_shared boolean default null)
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
      and (case when p_series is null then not p_direct or not exists (select 1 from book x where x.work_id = b.work_id and x.series_id is not null)
                else b.series_id = p_series or (not p_direct and b.series_id in (select series_below(p_series))) end)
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
    where (p_status is null or w.status = p_status) and (p_shared is null or w.id in (select my_works(p_shared)))
    order by r.series nulls last, r.series_no nulls last, r.title, w.id
    limit least(greatest(p_limit, 1), 200) offset greatest(p_offset, 0)
  )
  select p.id, p.status, p.finished_on::text, p.title,
    (select string_agg(a.name || case when ba.role in ('', '著') then '' else '（' || ba.role || '）' end, '、' order by ba.position)
       from book_author ba join author_name a on a.id = ba.author_name_id where ba.book_id = p.book_id),
    p.series, p.series_no,
    work_cover(p.id),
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

create or replace function search_shared_books(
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
    work_cover(p.id),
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

commit;
