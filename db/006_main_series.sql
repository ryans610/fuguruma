-- 主系列和裡面的系列分開記，名稱可以相同。在 001 到 005 之後，以擁有者身分執行一次。
-- 要先執行再部署。中間這段時間舊版 API 仍可運作，但不要整理系列。
begin;

-- 主系列只用來分組，不直接放書。同一個名稱可以有一個主系列和一個系列，彼此沒有關聯
alter table series add column is_main boolean not null default false,
  drop constraint series_owner_id_name_key,
  add unique (owner_id, name, is_main);

-- 主系列的名稱只是名稱，不影響匯入時認得舊名稱
create or replace function series_name_taken() returns trigger language plpgsql as $$
begin
  if not new.is_main then delete from series_alias where owner_id = new.owner_id and name = new.name; end if;
  return null;
end $$;

-- ── 現有資料：底下有系列的改成主系列。自己有書的拆成兩筆，書留在原本那筆 ──
update series s set is_main = true
  where exists (select 1 from series c where c.parent_id = s.id) and not exists (select 1 from book b where b.series_id = s.id);
insert into series (owner_id, name, parent_id, is_main)
  select s.owner_id, s.name, s.parent_id, true from series s where not s.is_main and exists (select 1 from series c where c.parent_id = s.id);
-- 執行前名稱不會重複，所以同名的一定是剛拆出來的
update series c set parent_id = m.id from series s join series m on m.owner_id = s.owner_id and m.name = s.name and m.is_main
  where c.parent_id = s.id and not s.is_main;
update series s set parent_id = m.id from series m where m.owner_id = s.owner_id and m.name = s.name and m.is_main and not s.is_main;

-- ── 書上寫的系列名稱要歸到哪個系列，沒有就建立。只有同名的主系列時，放在它底下 ──
create function series_for(p_name text) returns uuid language plpgsql as $$
declare known series;
begin
  select s.* into known from series_alias a join series s on s.id = a.series_id where a.name = p_name;
  if known.id is not null and not known.is_main then return known.id; end if;
  p_name := coalesce(known.name, p_name);
  insert into series (owner_id, name, parent_id) values (current_user_id(), p_name, (select id from series where name = p_name and is_main))
    on conflict (owner_id, name, is_main) do nothing;
  return (select id from series where name = p_name and not is_main);
end $$;

-- ── 合併系列：主系列和主系列合併，系列和系列合併。兩種都有選到時，合併後的系列放在合併後的主系列底下 ──
create or replace function merge_series(ids uuid[], p_name text) returns uuid language plpgsql as $$
declare v_main uuid; v_plain uuid; gone_main uuid[]; gone_plain uuid[]; gone uuid[]; top uuid; has_plain boolean;
begin
  has_plain := exists (select 1 from series where id = any (ids) and not is_main);
  select id into v_main from series where name = p_name and is_main;
  select id into v_plain from series where name = p_name and not is_main;
  select array_agg(id order by array_position(ids, id)) into gone_main from series where id = any (ids) and is_main and id is distinct from v_main;
  select array_agg(id order by array_position(ids, id)) into gone_plain from series where id = any (ids) and not is_main and id is distinct from v_plain;
  gone := coalesce(gone_main, '{}') || coalesce(gone_plain, '{}');
  if gone = '{}' then return null; end if;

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

drop function list_series();
create function list_series() returns table ("Id" uuid, "Name" text, "ParentId" uuid, "IsMain" boolean, "Count" bigint, "Own" bigint, "Aliases" text[]) language sql stable as $$
  with recursive t as (
    select s.id as root, s.id from series s
    union select t.root, s.id from series s join t on s.parent_id = t.id)
  select r.id, r.name, r.parent_id, r.is_main, count(distinct b.work_id), count(distinct b.work_id) filter (where b.series_id = r.id),
    array(select a.name from series_alias a where a.series_id = r.id order by a.name)
  from series r join t on t.root = r.id left join book b on b.series_id = t.id
  group by r.id order by r.name, r.is_main desc
$$;

-- ── 匯入：系列改用 series_for 找 ──────────────────────────────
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
        if coalesce(it ->> 'series', '') <> '' then v_ser := series_for(it ->> 'series'); end if;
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

commit;
