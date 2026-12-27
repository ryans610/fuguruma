-- 用法：在空的測試資料庫，以擁有者依序執行所有 db/*.sql 之後再執行本檔。任何一項不符就中止。
\set ON_ERROR_STOP on
begin;
insert into app_user (id, email, is_admin) values
  ('00000000-0000-0000-0000-00000000000a', 'a@example.com', true), ('00000000-0000-0000-0000-00000000000b', 'b@example.com', false);
insert into person (id, name) values ('10000000-0000-0000-0000-000000000001', '測試作家'), ('10000000-0000-0000-0000-000000000002', '另一人');
insert into author_name (id, name, person_id) values
  ('20000000-0000-0000-0000-000000000001', '筆名甲', '10000000-0000-0000-0000-000000000001'),
  ('20000000-0000-0000-0000-000000000002', '筆名乙', '10000000-0000-0000-0000-000000000001');
insert into publisher_group (id, name) values ('30000000-0000-0000-0000-000000000001', '大集團');
insert into publisher (id, name, group_id) values
  ('40000000-0000-0000-0000-000000000001', '青空', '30000000-0000-0000-0000-000000000001'), ('40000000-0000-0000-0000-000000000002', '綠野', '30000000-0000-0000-0000-000000000001');
insert into publisher_name (id, name, publisher_id) values
  ('50000000-0000-0000-0000-000000000001', '青空文化', '40000000-0000-0000-0000-000000000001'),
  ('50000000-0000-0000-0000-000000000002', '青空出版有限公司', '40000000-0000-0000-0000-000000000001'),
  ('50000000-0000-0000-0000-000000000003', '綠野書房', '40000000-0000-0000-0000-000000000002');

create function pg_temp.eq(what text, got anyelement, want anyelement) returns void language plpgsql as
$$ begin if got is distinct from want then raise exception '% : 得到 %，預期 %', what, got, want; end if; end $$;
create function pg_temp.n(q text, person uuid default null, pub uuid default null, grp uuid default null, ser uuid default null, kind text default null)
returns bigint language sql as $$ select count(*) from search_books(q, person, pub, grp, ser, kind, null, 100, 0) $$;

set local role fuguruma_app;
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000a', true);
insert into series (id, owner_id, name) values ('60000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000a', '星海系列');
insert into book (id, owner_id, isbn, title, publisher_name_id, series_id, series_no) values
  ('70000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000a', 9780306406157, '第二集', '50000000-0000-0000-0000-000000000001', '60000000-0000-0000-0000-000000000001', 2),
  ('70000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-00000000000a', null, '第一集', '50000000-0000-0000-0000-000000000002', '60000000-0000-0000-0000-000000000001', 1),
  ('70000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-00000000000a', null, '100% 純果汁', '50000000-0000-0000-0000-000000000003', null, null);
insert into book_author (owner_id, book_id, author_name_id) values
  ('00000000-0000-0000-0000-00000000000a', '70000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001'),
  ('00000000-0000-0000-0000-00000000000a', '70000000-0000-0000-0000-000000000002', '20000000-0000-0000-0000-000000000002');
insert into copy (owner_id, book_id, kind) values
  ('00000000-0000-0000-0000-00000000000a', '70000000-0000-0000-0000-000000000001', 'paper'),
  ('00000000-0000-0000-0000-00000000000a', '70000000-0000-0000-0000-000000000001', 'ebook');

select pg_temp.eq('全部', pg_temp.n(''), 3::bigint);
select pg_temp.eq('搜一個筆名，找到同一人的兩本', pg_temp.n('筆名甲'), 2::bigint);
select pg_temp.eq('搜本名', pg_temp.n('測試作家'), 2::bigint);
select pg_temp.eq('搜出版社舊名，找到同一家的兩本', pg_temp.n('青空文化'), 2::bigint);
select pg_temp.eq('搜集團', pg_temp.n('大集團'), 3::bigint);
select pg_temp.eq('篩集團', pg_temp.n('', grp => '30000000-0000-0000-0000-000000000001'), 3::bigint);
select pg_temp.eq('篩出版社', pg_temp.n('', pub => '40000000-0000-0000-0000-000000000001'), 2::bigint);
select pg_temp.eq('篩電子書', pg_temp.n('', kind => 'ebook'), 1::bigint);
select pg_temp.eq('搜 ISBN 含連字號', pg_temp.n('978-0-306-40615-7'), 1::bigint);
select pg_temp.eq('百分號不是萬用字元', pg_temp.n('%'), 1::bigint);
select pg_temp.eq('系列依集數排序', (select "Title" from search_books('星海', null, null, null, null, null, null, 1, 0)), '第一集'::text);
select pg_temp.eq('紙本與電子並存', (select "Kinds" from search_books('第二集', null, null, null, null, null, null, 1, 0)), 'ebook,paper'::text);


-- ── 閱讀狀態與版本連結 ──
create function pg_temp.w(t text) returns uuid language sql as $$ select work_id from book where title = t $$;
select pg_temp.eq('新書自動有作品', (select count(*) from work), 3::bigint);
update work set status = 'finished', finished_on = '2026-05-01' where id = pg_temp.w('第二集');
select link_works(array[pg_temp.w('第一集'), pg_temp.w('第二集')]);
select pg_temp.eq('兩本合成一個作品，空的作品清掉', (select count(*) from work), 2::bigint);
select pg_temp.eq('合併後取最前面的進度', (select status || finished_on::text from work where id = pg_temp.w('第一集')), 'finished2026-05-01'::text);
select pg_temp.eq('搜尋一個作品一列', pg_temp.n('筆名甲'), 1::bigint);
select pg_temp.eq('列出兩個版本', (select jsonb_array_length("Editions"::jsonb) from search_books('星海', null, null, null, null, null, null, 9, 0)), 2);
select pg_temp.eq('篩已讀', (select count(*) from search_books('', null, null, null, null, null, 'finished', 9, 0)), 1::bigint);
select split_book((select id from book where title = '第二集'));
select pg_temp.eq('拆開後狀態保留', (select count(*) from work where status = 'finished'), 2::bigint);

-- ── 匯入 ──
create function pg_temp.imp(j jsonb) returns text language sql as $$ select concat_ws('/', "Added", "Attached", "Updated", "Unchanged") from import_books('readmoo', 'Readmoo 讀墨', j) $$;
select pg_temp.eq('匯入：新增一本、併到現有 ISBN 一本', pg_temp.imp('[
  {"externalId":"1","title":"山徑筆記","isbn":null,"status":"reading","authors":[{"name":"筆名甲","role":"著"},{"name":"新譯者","role":"譯"}],"publisher":"新出版社","series":"套書"},
  {"externalId":"2","title":"別的書名","isbn":9780306406157,"status":"unread"}]'), '1/1/0/0'::text);
select pg_temp.eq('併入現有的書不會把已讀改回未讀', (select status from work where id = pg_temp.w('第二集')), 'finished'::text);
select pg_temp.eq('重複匯入：讀完了就更新', pg_temp.imp('[{"externalId":"1","title":"山徑筆記","status":"finished","finishedOn":"2026-12-01"},{"externalId":"2","title":"x","status":"unread"}]'), '0/0/1/1'::text);
select pg_temp.eq('完讀日', (select finished_on from work where id = pg_temp.w('山徑筆記')), '2026-12-01'::date);
select pg_temp.eq('重複匯入：不會倒退', pg_temp.imp('[{"externalId":"1","title":"山徑筆記","status":"unread"}]'), '0/0/0/1'::text);

select pg_temp.eq('匯入：集數', pg_temp.imp('[{"externalId":"no1","title":"有集數的書","series":"套書","seriesNo":1.5}]'), '1/0/0/0'::text);
select pg_temp.eq('匯入：集數寫進書裡，沒有送就是空的', (select array_agg(series_no order by title) from book where title in ('山徑筆記', '有集數的書')), array[null, 1.5]::numeric[]);
update book set series_no = 2 where title = '有集數的書';
select pg_temp.imp('[{"externalId":"no1","title":"有集數的書","series":"套書","seriesNo":1.5}]');
select pg_temp.eq('重複匯入：不蓋掉改過的集數', (select series_no from book where title = '有集數的書'), 2::numeric);
delete from book where title = '有集數的書';

-- ── 版本建議 ──
select pg_temp.eq('書名正規化', norm_title('山徑筆記【暢銷增訂版】'), norm_title('山徑 筆記'));
select pg_temp.eq('上下冊不能當成同一本', norm_title('星海（上）') = norm_title('星海（下）'), false);
insert into book (id, owner_id, title) values ('70000000-0000-0000-0000-000000000009', current_user_id(), '山徑筆記（二版）：在雲裡走路');
insert into book_author (owner_id, book_id, author_name_id) select current_user_id(), '70000000-0000-0000-0000-000000000009', id from author_name where name = '筆名乙';
insert into book (owner_id, title) values (current_user_id(), '河（上）'), (current_user_id(), '河（下）');
select pg_temp.eq('建議：不同筆名、有無副標都認得', (select count(*) from suggest_links()), 1::bigint);
select pg_temp.eq('只看某個作品', (select count(*) from suggest_links(pg_temp.w('河（上）'))), 0::bigint);
insert into copy (owner_id, book_id, kind) select owner_id, id, 'paper' from book where title = '第一集';

-- ── 系列的上下層 ──
insert into series (id, owner_id, name) values ('60000000-0000-0000-0000-000000000002', current_user_id(), '大宇宙'), ('60000000-0000-0000-0000-000000000003', current_user_id(), '星海外傳');
update series set parent_id = '60000000-0000-0000-0000-000000000002' where name = '星海系列';
update series set parent_id = '60000000-0000-0000-0000-000000000001' where name = '星海外傳';
insert into book (owner_id, title, series_id) values (current_user_id(), '外傳一', '60000000-0000-0000-0000-000000000003');
select pg_temp.eq('篩最上層，找到底下兩層的書', pg_temp.n('', ser => '60000000-0000-0000-0000-000000000002'), 3::bigint);
select pg_temp.eq('只找直接屬於的', (select count(*) from search_books('', null, null, null, '60000000-0000-0000-0000-000000000001', null, null, 9, 0, true)), 2::bigint);
select pg_temp.eq('搜最上層的名稱', pg_temp.n('大宇宙'), 3::bigint);
select pg_temp.eq('本數包含底下各層', (select "Count" || '/' || "Own" from list_series() where "Name" = '星海系列'), '3/2'::text);
select pg_temp.eq('詳細資料列出各層系列', (select work_detail(pg_temp.w('外傳一'))::jsonb #> '{editions,0,series}'), '["大宇宙", "星海系列", "星海外傳"]'::jsonb);
update series set parent_id = '60000000-0000-0000-0000-000000000003' where name = '大宇宙';
select pg_temp.eq('就算繞成一圈也查得完', pg_temp.n('大宇宙'), 3::bigint);
select pg_temp.eq('繞成一圈時詳細資料也查得完', work_detail(pg_temp.w('外傳一')) is not null, true);
update series set parent_id = null where name = '大宇宙';

select pg_temp.w('外傳一') as a_work \gset

-- ── 標籤 ──
insert into work_tag select owner_id, id, '科幻' from work where id in (pg_temp.w('第一集'), pg_temp.w('外傳一'));
insert into work_tag select owner_id, id, '想重看' from work where id = pg_temp.w('第二集');
select pg_temp.eq('搜標籤', pg_temp.n('科幻'), 2::bigint);
select pg_temp.eq('沒有系列的書：任何一個版本在系列裡就不算', (select array_agg("Title" order by "Title") from search_books('', null, null, null, null, null, null, 99, 0, true)),
  (select array_agg(t order by t) from (select (select b.title from book b where b.work_id = w.id order by b.created_at, b.id limit 1) t from work w
     where exists (select 1 from book b where b.work_id = w.id) and not exists (select 1 from book b where b.work_id = w.id and b.series_id is not null)) x));
select pg_temp.eq('篩標籤要完全相同', (select count(*) from search_books('', null, null, null, null, null, null, 9, 0, false, '科')), 0::bigint);
select pg_temp.eq('篩標籤', (select "Tags" from search_books('', null, null, null, null, null, null, 9, 0, false, '想重看')), array['想重看']);
select link_works(array[pg_temp.w('第一集'), pg_temp.w('第二集')]);
select pg_temp.eq('連結後標籤合在一起', (select string_agg(name, ',' order by name) from work_tag where work_id = pg_temp.w('第一集')), '想重看,科幻'::text);
select split_book((select id from book where title = '第二集'));
select pg_temp.eq('拆開後各留一份', (select count(*) from work_tag where work_id in (pg_temp.w('第一集'), pg_temp.w('第二集'))), 4::bigint);

-- ── 合併系列 ──
savepoint before_merge;
create function pg_temp.s(t text, main boolean default false) returns uuid language sql as $$ select id from series where name = t and is_main = main $$;
-- 主系列 大宇宙 > 主系列 星海系列 > 系列 星海系列、星海外傳
update series set is_main = true where name = '大宇宙';
insert into series (owner_id, name, parent_id, is_main) values (current_user_id(), '星海系列', pg_temp.s('大宇宙', true), true);
update series set parent_id = pg_temp.s('星海系列', true) where name in ('星海系列', '星海外傳') and not is_main;
-- 頭尾合併，中間的不能繞成一圈
select merge_series(array[pg_temp.s('星海外傳'), pg_temp.s('大宇宙', true)], '星海外傳');
select pg_temp.eq('合併到最底層：主系列在最上面', (select parent_id from series where name = '星海外傳' and is_main), null::uuid);
select pg_temp.eq('合併到最底層：中間的和同名的都在它底下', (select count(*) from series where parent_id = pg_temp.s('星海外傳', true)), 2::bigint);
select merge_series(array[pg_temp.s('星海系列'), pg_temp.s('星海外傳')], '星海系列');
select pg_temp.eq('只合併系列：主系列還在', (select count(*) from series where is_main), 2::bigint);
select pg_temp.eq('只合併系列：書不會放進主系列', (select count(*) from book b join series s on s.id = b.series_id where s.is_main), 0::bigint);
select merge_series(array[pg_temp.s('星海系列', true), pg_temp.s('星海外傳', true), pg_temp.s('星海系列')], '全新名稱');
select pg_temp.eq('合併成新名稱：主系列和系列各一個', (select count(*) from series where name <> '套書'), 2::bigint);
select pg_temp.eq('合併成新名稱：書都移過去', pg_temp.n('', ser => pg_temp.s('全新名稱', true)), 3::bigint);
select pg_temp.eq('記得所有舊名稱', (select "Aliases" from list_series() where "Name" = '全新名稱' and not "IsMain") @> array['大宇宙', '星海系列', '星海外傳'], true);
select pg_temp.eq('舊名稱還搜得到', pg_temp.n('大宇宙'), 3::bigint);
select pg_temp.imp('[{"externalId":"m1","title":"新的一集","series":"星海系列"}]');
select pg_temp.eq('匯入舊名稱，歸到合併後的系列', (select series_id from book where title = '新的一集'), pg_temp.s('全新名稱'));
insert into series (owner_id, name, is_main) values (current_user_id(), '大宇宙', true);
select pg_temp.eq('主系列的名稱不影響舊名稱', (select count(*) from series_alias where name = '大宇宙'), 1::bigint);
insert into series (owner_id, name) values (current_user_id(), '大宇宙');
select pg_temp.eq('舊名稱被正式使用後就不再是舊名稱', (select count(*) from series_alias where name = '大宇宙'), 0::bigint);
select pg_temp.eq('只選自己不會合併', merge_series(array[pg_temp.s('全新名稱')], '全新名稱'), null::uuid);
select series_for('沒看過的');
select pg_temp.eq('沒看過的系列名稱：建立在最上層', (select count(*) from series where name = '沒看過的' and parent_id is null and not is_main), 1::bigint);
insert into series (owner_id, name, is_main) values (current_user_id(), '只有主系列', true);
select series_for('只有主系列');
select pg_temp.eq('書寫的是主系列的名稱：放在它底下', (select parent_id from series where name = '只有主系列' and not is_main), pg_temp.s('只有主系列', true));
rollback to before_merge;

select set_config('test.a_work', :'a_work', true);

-- 換成 B
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000b', true);
select pg_temp.eq('B 看不到 A 的書', pg_temp.n(''), 0::bigint);
select pg_temp.eq('B 看不到 A 的作品', (select count(*) from work), 0::bigint);
select pg_temp.eq('B 不能動 A 的作品', link_works(array(select id from work)), null::uuid);
select pg_temp.eq('B 看不到 A 的系列', (select count(*) from series), 0::bigint);
select pg_temp.eq('B 看不到 A 的標籤', (select count(*) from work_tag), 0::bigint);
select pg_temp.eq('B 不能合併 A 的系列', merge_series(array['60000000-0000-0000-0000-000000000001']::uuid[], '偷來的'), null::uuid);
do $$ begin
  insert into work_tag select current_user_id(), current_setting('test.a_work')::uuid, '偷貼';
  set constraints all immediate;
  raise exception 'B 竟然能在 A 的書上加標籤';
exception when foreign_key_violation then null; end $$;
do $$ begin
  insert into series_alias values (current_user_id(), '偷用', '60000000-0000-0000-0000-000000000001');
  set constraints all immediate;
  raise exception 'B 竟然能把名稱指到 A 的系列';
exception when foreign_key_violation then null; end $$;
select pg_temp.eq('B 看不到 A 的詳細資料', work_detail(:'a_work'), null::text);
do $$ begin
  insert into series (owner_id, name, parent_id) values (current_user_id(), 'B 的系列', '60000000-0000-0000-0000-000000000001');
  set constraints all immediate;
  raise exception 'B 竟然能掛到 A 的系列底下';
exception when foreign_key_violation then null; end $$;
do $$ begin
  insert into book (owner_id, title) values ('00000000-0000-0000-0000-00000000000a', '冒名');
  raise exception 'B 竟然能寫入 A 的書';
exception when insufficient_privilege then null; end $$;
do $$ begin
  insert into book (owner_id, title, series_id) values ('00000000-0000-0000-0000-00000000000b', '偷用系列', '60000000-0000-0000-0000-000000000001');
  set constraints all immediate;
  raise exception 'B 竟然能引用 A 的系列';
exception when foreign_key_violation then null; end $$;
do $$ begin
  update app_user set is_admin = true;
  raise exception 'API 帳號竟然能改管理員權限';
exception when insufficient_privilege then null; end $$;

-- B 的個人覆寫不影響 A
insert into author_name_override values ('00000000-0000-0000-0000-00000000000b', '20000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000002');
select pg_temp.eq('B 看到自己的覆寫', (select person_id from author_name_effective where name = '筆名甲'), '10000000-0000-0000-0000-000000000002'::uuid);
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000a', true);
select pg_temp.eq('A 不受 B 影響', (select person_id from author_name_effective where name = '筆名甲'), '10000000-0000-0000-0000-000000000001'::uuid);

-- 沒登入什麼都看不到
select set_config('app.user_id', '', true);
select pg_temp.eq('未登入', pg_temp.n(''), 0::bigint);

-- 每一本的說明：找得到，別人看不到
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000a', true);
update copy set note = '封面錯印 HANDDOOK' where id = (select c.id from copy c join book b on b.id = c.book_id where b.title = '第一集' limit 1);
select pg_temp.eq('搜尋每一本的說明', pg_temp.n('handdook'), 1::bigint);
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000b', true);
select pg_temp.eq('別人找不到我的說明', pg_temp.n('handdook'), 0::bigint);

-- ── 書名的別名 ──
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000a', true);
insert into work_alias values ('00000000-0000-0000-0000-00000000000a', pg_temp.w('第一集'), '星海的開端');
select pg_temp.eq('用別名搜尋書名', pg_temp.n('星海的開端'), 1::bigint);
select pg_temp.eq('詳細資料有別名', work_detail(pg_temp.w('第一集'))::jsonb -> 'aliases', '["星海的開端"]'::jsonb);
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000b', true);
select pg_temp.eq('別人用不到我的別名', pg_temp.n('星海的開端'), 0::bigint);

-- ── 群組開放 ──
-- a 和 b 在同一群，b 和 c 在另一群，d 沒有群組
reset role;
insert into app_user (id, email, display_name) values ('00000000-0000-0000-0000-00000000000c', 'c@example.com', 'c@example.com'), ('00000000-0000-0000-0000-00000000000d', 'd@example.com', '丁');
update app_user set display_name = '甲' where id = '00000000-0000-0000-0000-00000000000a';
insert into user_group (id, name) values ('80000000-0000-0000-0000-000000000001', '一群'), ('80000000-0000-0000-0000-000000000002', '二群');
insert into user_group_member values
  ('80000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000a'), ('80000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000b'),
  ('80000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-00000000000b'), ('80000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-00000000000c');
create function pg_temp.sh(q text default '', p_owner uuid default null) returns bigint language sql as $$ select count(*) from search_shared_books(q, p_owner, null, null, null, null, null, null, 100, 0) $$;
create function pg_temp.be(u text) returns void language sql as $$ select set_config('app.user_id', '00000000-0000-0000-0000-00000000000' || u, true) $$;
grant execute on function pg_temp.sh(text, uuid), pg_temp.be(text) to fuguruma_app;
set local role fuguruma_app;

select pg_temp.be('b');
select pg_temp.eq('預設不開放', pg_temp.sh(), 0::bigint);
select pg_temp.eq('b 在兩個群組，兩邊的人都看得到名字', (select count(*) from group_peers()), 2::bigint);
select pg_temp.eq('不能把信箱給別人看', (select "Name" from group_peers() where "Id" = '00000000-0000-0000-0000-00000000000c'), '群組成員'::text);
select pg_temp.be('a');
select set_share_default(true);
select pg_temp.eq('只改到自己的預設', (select count(*) from app_user where share_default), 1::bigint);
select pg_temp.eq('自己的書不算別人的', pg_temp.sh(), 0::bigint);
select pg_temp.be('b');
select pg_temp.eq('同群組看得到', pg_temp.sh('100%'), 1::bigint);
select pg_temp.eq('標示是誰的', (select "OwnerName" from search_shared_books('100%', null, null, null, null, null, null, null, 9, 0)), '甲'::text);
select pg_temp.eq('群組成員的書也能用別名和說明找', pg_temp.sh('星海的開端') + pg_temp.sh('handdook'), 2::bigint);
select pg_temp.eq('自己的清單不會混進別人的書', pg_temp.n('100%'), 0::bigint);
select pg_temp.eq('資料表仍然讀不到別人的書', (select count(*) from book where owner_id <> current_user_id()), 0::bigint);
select pg_temp.be('c');
select pg_temp.eq('不同群組看不到', pg_temp.sh(), 0::bigint);
select pg_temp.eq('指定不同群組的人也看不到', pg_temp.sh('', '00000000-0000-0000-0000-00000000000a'), 0::bigint);
select pg_temp.be('d');
select pg_temp.eq('沒有群組看不到', pg_temp.sh(), 0::bigint);
select set_config('app.user_id', '', true);
select pg_temp.eq('沒登入看不到', pg_temp.sh(), 0::bigint);
select pg_temp.eq('沒登入看不到任何書名', (select count(*) from visible_titles()), 0::bigint);

-- 書 → 系列或作者 → 使用者預設。系列和作者衝突時不開放優先
select pg_temp.be('a');
insert into author_name_override values ('00000000-0000-0000-0000-00000000000a', '20000000-0000-0000-0000-000000000002', '10000000-0000-0000-0000-000000000001') on conflict do nothing;
create function pg_temp.src(t text) returns text language sql as $$ select m.source || case when m.shared then '開' else '關' end from my_sharing(pg_temp.w(t)) m $$;
select pg_temp.eq('使用者預設', pg_temp.src('100% 純果汁'), 'default開'::text);
insert into author_share values ('00000000-0000-0000-0000-00000000000a', '20000000-0000-0000-0000-000000000001', false);
select pg_temp.eq('作者設在一個署名，同一人的另一個署名也算', pg_temp.src('第一集'), 'rule關'::text);
update series set shared = true where id = (select series_id from book where title = '第一集');
select pg_temp.eq('系列開放、作者不開放，以不開放為準', pg_temp.src('第一集'), 'rule關'::text);
update work set shared = true where id = pg_temp.w('第一集');
select pg_temp.eq('個別書籍優先', pg_temp.src('第一集'), 'book開'::text);
select pg_temp.eq('搜尋：不開放的，用的是實際結果', (select bool_and(not m.shared) and count(*) = max("Total") from search_books('', null, null, null, null, null, null, 200, 0, false, null, false) b cross join lateral my_sharing(b."WorkId") m), true);
select pg_temp.eq('搜尋：開放和不開放加起來是全部', (select count(*) from search_books('', null, null, null, null, null, null, 200, 0, false, null, true)) + (select count(*) from search_books('', null, null, null, null, null, null, 200, 0, false, null, false)), (select count(*) from work));
select set_share_default(false);
select pg_temp.be('b');
select pg_temp.eq('搜尋：只看得到自己的開放設定', (select count(*) from my_works(true) m where m not in (select id from work)), 0::bigint);
select pg_temp.eq('書名：自己的全部，加上群組開放的', (select array_agg(distinct "Title" order by "Title") from visible_titles() where not "Mine"),
  (select array_agg(distinct t order by t) from (select "Title" as t from search_shared_books('', null, null, null, null, null, null, null, 200, 0) union
    select jsonb_array_elements_text(shared_work_detail("WorkId")::jsonb -> 'aliases') from search_shared_books('', null, null, null, null, null, null, null, 200, 0) union
    select e ->> 'title' from search_shared_books('', null, null, null, null, null, null, null, 200, 0), jsonb_array_elements("Editions"::jsonb) e) x));
select pg_temp.eq('書名：自己的', (select count(*) from visible_titles() where "Mine"), (select count(*) from book) + (select count(*) from work_alias));
select pg_temp.eq('只剩個別開放的書，和開放的系列底下那一層的書', (select array_agg("Title" order by "Title") from search_shared_books('', null, null, null, null, null, null, null, 9, 0)), array['外傳一', '第一集']);

-- 封面：開放的看得到，沒開放的看不到
select pg_temp.be('a');
insert into book_cover select owner_id, id, 'image/png', '\x89504e47' from book where title in ('第一集', '第二集');
create temp table shot as select title, id from book where title in ('第一集', '第二集');
insert into copy_cover select distinct on (book_id) owner_id, id, 'image/png', '\x89504e47' from copy where book_id in (select id from shot);
insert into shot select '這一本：' || s.title, c.copy_id from copy_cover c join copy k on k.id = c.copy_id join shot s on s.id = k.book_id;
select pg_temp.be('b');
select pg_temp.eq('群組看得到開放的封面', (select count(*) from cover_image((select id from shot where title = '第一集'))), 1::bigint);
select pg_temp.eq('沒開放的封面看不到', (select count(*) from cover_image((select id from shot where title = '第二集'))), 0::bigint);
select pg_temp.eq('封面資料表讀不到別人的', (select count(*) from book_cover), 0::bigint);
select pg_temp.eq('某一本的封面也一樣：開放的', (select count(*) from cover_image((select id from shot where title = '這一本：第一集'))), 1::bigint);
select pg_temp.eq('某一本的封面也一樣：沒開放的', (select count(*) from cover_image((select id from shot where title = '這一本：第二集'))), 0::bigint);
select pg_temp.eq('某一本的封面資料表讀不到別人的', (select count(*) from copy_cover), 0::bigint);
select pg_temp.eq('直接問別人的作品用哪張封面', work_cover((select "WorkId" from search_shared_books('', null, null, null, null, null, null, null, 1, 0))), null);
select pg_temp.be('d');
select pg_temp.eq('不同群組看不到封面', (select count(*) from shot s, cover_image(s.id)), 0::bigint);
select pg_temp.be('b');

-- 看得到也不能改
do $$ declare w uuid; n int; begin
  select "WorkId" into w from search_shared_books('', null, null, null, null, null, null, null, 1, 0);
  update work set status = 'reading' where id = w; get diagnostics n = row_count;
  if n > 0 then raise exception 'B 竟然能改 A 開放的書'; end if;
  delete from book where work_id = w; get diagnostics n = row_count;
  if n > 0 then raise exception 'B 竟然能刪 A 開放的書'; end if;
end $$;
do $$ begin
  perform 1 from user_group_member;
  raise exception 'API 帳號竟然能直接讀群組';
exception when insufficient_privilege then null; end $$;
do $$ begin
  insert into user_group_member values ('80000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000d');
  raise exception 'API 帳號竟然能把人加進群組';
exception when insufficient_privilege then null; end $$;
do $$ begin
  update app_user set share_default = true;
  raise exception 'API 帳號竟然能改所有人的預設';
exception when insufficient_privilege then null; end $$;
do $$ begin
  perform * from work_sharing(array['00000000-0000-0000-0000-00000000000a'::uuid]);
  raise exception 'API 帳號竟然能直接問別人的設定';
exception when insufficient_privilege then null; end $$;
do $$ begin
  perform 1 from catalog_book;
  insert into catalog_book (isbn, title) values (9789571234564, '不能寫');
  raise exception 'API 帳號竟然能改出版社目錄';
exception when insufficient_privilege then null; end $$;
select pg_temp.be('a');
delete from author_share;

-- 刪書會一起刪作者關聯與持有版本；刪系列只清掉書的系列欄位
select set_config('app.user_id', '00000000-0000-0000-0000-00000000000a', true);
delete from book where title = '第二集';
delete from series where name = '星海系列';
set constraints all immediate;
select pg_temp.eq('版本一起刪除', (select count(*) from copy where kind = 'paper'), 1::bigint);
select pg_temp.eq('刪掉上層，底下的系列還在', (select count(*) from series where name = '星海外傳' and parent_id is null), 1::bigint);
select pg_temp.eq('書還在、系列清空', (select count(*) from book where title = '第一集' and series_id is null), 1::bigint);
select pg_temp.eq('沒有孤兒作品', (select count(*) from work w where not exists (select 1 from book b where b.work_id = w.id)), 0::bigint);
rollback;
\echo 資料庫測試全部通過
