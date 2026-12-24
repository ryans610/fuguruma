-- 系列的上下層、藏書詳細資料。在 001、002、003 之後，以擁有者身分執行一次。
-- 舊版 API 在這份檔案執行後仍可正常運作，所以要先執行再部署。
begin;

-- 上層系列。由 API 避免繞成一圈，底下的遞迴查詢遇到圈也會停
alter table series add column parent_id uuid check (parent_id <> id),
  add foreign key (owner_id, parent_id) references series (owner_id, id) on delete set null (parent_id) deferrable initially deferred;
create index on series (parent_id);

-- 這個系列和底下所有層
create function series_below(p_root uuid) returns setof uuid language sql stable as $$
  with recursive t as (
    select s.id from series s where s.id = p_root
    union select s.id from series s join t on s.parent_id = t.id)
  select id from t
$$;

-- 本數以作品計算，並包含底下各層；Own 只算直接屬於這個系列的
create function list_series() returns table ("Id" uuid, "Name" text, "ParentId" uuid, "Count" bigint, "Own" bigint) language sql stable as $$
  with recursive t as (
    select s.id as root, s.id from series s
    union select t.root, s.id from series s join t on s.parent_id = t.id)
  select r.id, r.name, r.parent_id, count(distinct b.work_id), count(distinct b.work_id) filter (where b.series_id = r.id)
  from series r join t on t.root = r.id left join book b on b.series_id = t.id
  group by r.id order by r.name
$$;

-- ── 一個作品的完整資料。series 從最上層排到最下層 ────────────
create function work_detail(p_work uuid) returns text language sql stable as $$
  select jsonb_build_object('workId', w.id, 'status', w.status, 'finishedOn', w.finished_on, 'editions',
    (select jsonb_agg(jsonb_build_object('id', b.id, 'title', b.title, 'isbn', b.isbn::text, 'pubDate', b.pub_date, 'coverUrl', b.cover_url, 'note', b.note,
        'seriesNo', b.series_no,
        'series', (with recursive up as (
                     select s.name, s.parent_id, 0 as n from series s where s.id = b.series_id
                     union all select s.name, s.parent_id, up.n + 1 from series s join up on s.id = up.parent_id where up.n < 20)
                   select coalesce(jsonb_agg(up.name order by up.n desc), '[]') from up),
        'authors', (select coalesce(jsonb_agg(jsonb_build_object('name', a.name, 'role', ba.role, 'canonical', p.name) order by ba.position), '[]')
                    from book_author ba join author_name_effective a on a.id = ba.author_name_id left join person p on p.id = a.person_id where ba.book_id = b.id),
        'publisher', pn.name, 'publisherCanonical', pub.name, 'groupName', g.name,
        'copies', (select coalesce(jsonb_agg(jsonb_build_object('kind', c.kind, 'platform', c.platform, 'location', c.location) order by c.created_at, c.id), '[]')
                   from copy c where c.book_id = b.id)) order by b.created_at, b.id)
     from book b left join publisher_name_effective pn on pn.id = b.publisher_name_id
     left join publisher pub on pub.id = pn.publisher_id left join publisher_group g on g.id = pub.group_id
     where b.work_id = w.id))::text
  from work w where w.id = p_work
$$;

-- ── 搜尋：系列包含底下各層。p_direct 只找直接屬於這個系列的 ──
drop function search_books(text, uuid, uuid, uuid, uuid, text, text, int, int);
create function search_books(
  q text, p_person uuid, p_publisher uuid, p_group uuid, p_series uuid, p_kind text, p_status text, p_limit int, p_offset int,
  p_direct boolean default false)
returns table ("WorkId" uuid, "Status" text, "FinishedOn" text, "Title" text, "Authors" text, "Series" text, "SeriesNo" numeric, "CoverUrl" text,
               "Kinds" text, "Editions" text, "Total" bigint)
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
    select s.id from series s, needle where t <> '' and position(t in lower(s.name)) > 0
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
      and (p_person is null or exists (select 1 from book_author ba join author_name_effective a on a.id = ba.author_name_id
                                       where ba.book_id = b.id and a.person_id = p_person))
      and (t = '' or position(t in lower(b.title)) > 0 or position(t in lower(pn.name)) > 0 or b.series_id in (select id from hit_series)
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
