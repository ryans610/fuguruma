-- Fuguruma 資料庫結構。以資料庫擁有者身分執行一次（Neon SQL Editor 或 psql）。
begin;

-- 目前登入者。API 每次開啟連線時設定 app.user_id，RLS 依此隔離資料。
create function current_user_id() returns uuid language sql stable
as $$ select nullif(current_setting('app.user_id', true), '')::uuid $$;

-- ── 使用者（這張表就是登入白名單）────────────────────────────
create table app_user (
  id           uuid primary key default gen_random_uuid(),
  email        text not null unique check (email = lower(email)),
  google_sub   text unique,
  display_name text not null default '',
  is_admin     boolean not null default false,
  created_at   timestamptz not null default now()
);

-- ── 共用：作者。書上印的署名 → 真實人物 ─────────────────────
create table person (
  id   uuid primary key default gen_random_uuid(),
  name text not null
);
create table author_name (
  id        uuid primary key default gen_random_uuid(),
  name      text not null unique,
  person_id uuid references person on delete set null deferrable initially deferred
);
create index on author_name (person_id);

-- ── 共用：出版社。書上印的名稱 → 出版社 → 集團 ───────────────
create table publisher_group (
  id   uuid primary key default gen_random_uuid(),
  name text not null unique
);
create table publisher (
  id       uuid primary key default gen_random_uuid(),
  name     text not null,
  group_id uuid references publisher_group on delete set null deferrable initially deferred
);
create index on publisher (group_id);
create table publisher_name (
  id           uuid primary key default gen_random_uuid(),
  name         text not null unique,
  publisher_id uuid references publisher on delete set null deferrable initially deferred
);
create index on publisher_name (publisher_id);

-- ── 個人覆寫：只影響自己看到的對應 ──────────────────────────
create table author_name_override (
  owner_id       uuid not null references app_user on delete cascade,
  author_name_id uuid not null references author_name on delete cascade,
  person_id      uuid not null references person on delete cascade deferrable initially deferred,
  primary key (owner_id, author_name_id)
);
create table publisher_name_override (
  owner_id          uuid not null references app_user on delete cascade,
  publisher_name_id uuid not null references publisher_name on delete cascade,
  publisher_id      uuid not null references publisher on delete cascade deferrable initially deferred,
  primary key (owner_id, publisher_name_id)
);

-- ── 個人藏書 ────────────────────────────────────────────────
create table series (
  id       uuid primary key default gen_random_uuid(),
  owner_id uuid not null references app_user on delete cascade,
  name     text not null,
  unique (owner_id, name),
  unique (owner_id, id)
);
create table book (
  id                uuid primary key default gen_random_uuid(),
  owner_id          uuid not null references app_user on delete cascade,
  isbn              bigint check (isbn between 9780000000000 and 9799999999999),
  title             text not null check (title <> ''),
  publisher_name_id uuid references publisher_name deferrable initially deferred,
  series_id         uuid,
  series_no         numeric(8,2),
  pub_date          text not null default '',
  cover_url         text,
  note              text not null default '',
  created_at        timestamptz not null default now(),
  unique (owner_id, id),
  -- 複合外鍵：外鍵檢查不受 RLS 限制，所以連同 owner_id 一起比對，防止指到別人的系列
  foreign key (owner_id, series_id) references series (owner_id, id)
    on delete set null (series_id) deferrable initially deferred
);
create unique index book_owner_isbn on book (owner_id, isbn) where isbn is not null;
create index on book (publisher_name_id);
create index on book (series_id);

create table book_author (
  owner_id       uuid not null,
  book_id        uuid not null,
  author_name_id uuid not null references author_name deferrable initially deferred,
  role           text not null default '著',
  position       int  not null default 0,
  primary key (book_id, author_name_id, role),
  foreign key (owner_id, book_id) references book (owner_id, id) on delete cascade deferrable initially deferred
);
create index on book_author (author_name_id);

-- 同一本書可以同時有紙本與電子版
create table copy (
  id         uuid primary key default gen_random_uuid(),
  owner_id   uuid not null,
  book_id    uuid not null,
  kind       text not null check (kind in ('paper', 'ebook')),
  platform   text not null default '',
  location   text not null default '',
  created_at timestamptz not null default now(),
  foreign key (owner_id, book_id) references book (owner_id, id) on delete cascade deferrable initially deferred
);
create index on copy (owner_id, book_id);

-- ── 系統用 ──────────────────────────────────────────────────
create table lookup_cache (
  isbn       bigint primary key,
  payload    jsonb not null,
  fetched_at timestamptz not null default now()
);
-- 登入 cookie 的加密金鑰。不存起來的話，容器每次縮到零都會把所有人登出。
create table data_protection_key (
  id  bigint generated always as identity primary key,
  xml text not null
);

-- ── 套用覆寫後的對應 ────────────────────────────────────────
create view author_name_effective with (security_invoker = true) as
  select n.id, n.name, coalesce(o.person_id, n.person_id) as person_id, o.person_id is not null as is_override
  from author_name n
  left join author_name_override o on o.author_name_id = n.id and o.owner_id = current_user_id();
create view publisher_name_effective with (security_invoker = true) as
  select n.id, n.name, coalesce(o.publisher_id, n.publisher_id) as publisher_id, o.publisher_id is not null as is_override
  from publisher_name n
  left join publisher_name_override o on o.publisher_name_id = n.id and o.owner_id = current_user_id();

-- ── RLS ─────────────────────────────────────────────────────
do $$
declare t text;
begin
  foreach t in array array['series','book','book_author','copy','author_name_override','publisher_name_override'] loop
    execute format('alter table %I enable row level security', t);
    execute format('create policy owner_only on %I using (owner_id = (select current_user_id())) with check (owner_id = (select current_user_id()))', t);
  end loop;
end $$;

-- ── 搜尋。用任何一個筆名或出版社舊名，都會找到同一人／同一家的所有書 ──
create function search_books(
  q text, p_person uuid, p_publisher uuid, p_group uuid, p_series uuid, p_kind text, p_limit int, p_offset int)
returns table ("Id" uuid, "Isbn" bigint, "Title" text, "Authors" text, "Publisher" text, "PublisherCanonical" text,
               "GroupName" text, "Series" text, "SeriesNo" numeric, "PubDate" text, "CoverUrl" text, "Kinds" text, "Total" bigint)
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
  )
  select b.id, b.isbn, b.title,
    (select string_agg(a.name || case when ba.role in ('', '著') then '' else '（' || ba.role || '）' end, '、' order by ba.position)
       from book_author ba join author_name a on a.id = ba.author_name_id where ba.book_id = b.id),
    pn.name, pub.name, grp.name, s.name, b.series_no, b.pub_date, b.cover_url,
    (select string_agg(distinct c.kind, ',' order by c.kind) from copy c where c.book_id = b.id),
    count(*) over ()
  from book b
  cross join needle
  left join publisher_name_effective pn on pn.id = b.publisher_name_id
  left join publisher pub on pub.id = pn.publisher_id
  left join publisher_group grp on grp.id = pub.group_id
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
  order by s.name nulls last, b.series_no nulls last, b.title, b.id
  limit least(greatest(p_limit, 1), 200) offset greatest(p_offset, 0)
$$;

commit;
