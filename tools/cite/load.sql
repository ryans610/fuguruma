-- 把 cite.csv 寫進 catalog_book。只動有變的列，Neon 的歷史紀錄才不會變大。
-- 目錄裡消失的書多半是絕版，資料還有用，所以不刪。
\set ON_ERROR_STOP on
\set QUIET on
-- 出錯時不要印出整列內容，Actions 的紀錄是公開的
\set VERBOSITY terse
begin;
create temp table incoming (like catalog_book) on commit drop;
\copy incoming from 'cite.csv' with (format csv, encoding 'UTF8')
do $$ begin
  if (select count(*) from incoming) < (select count(*) from catalog_book) * 0.8 then
    raise exception '這次的目錄比現有的少太多，不更新';
  end if;
end $$;
with done as (
  insert into catalog_book as c select * from incoming
  on conflict (isbn) do update set (title, authors, publisher, series, pub_date, original_title, category, restricted)
    = (excluded.title, excluded.authors, excluded.publisher, excluded.series, excluded.pub_date, excluded.original_title, excluded.category, excluded.restricted)
  where c.* is distinct from excluded.*
  returning xmax = 0 as added)
select count(*) filter (where added) as "新增", count(*) filter (where not added) as "更新", (select count(*) from incoming) as "這次的目錄" from done;
commit;
