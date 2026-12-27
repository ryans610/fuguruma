-- 出版社公開提供下載的圖書目錄，目前只有城邦（含尖端）。由 .github/workflows/cite-monthly.yml 每月更新。
-- 版權是出版社的，只給登入的人查書，不能包進公開的映像檔。
-- 不是使用者的資料，所以沒有 owner_id 和 RLS。API 帳號只能讀。可以重新下載，備份時略過內容。
begin;

create table catalog_book (
  isbn           bigint primary key,
  title          text not null,
  authors        jsonb not null default '[]',   -- [{"name": "…", "role": "譯"}]
  publisher      text not null default '',
  series         text not null default '',      -- 出版社的書系，不是作品的系列
  pub_date       text not null default '',
  original_title text not null default '',
  category       text not null default '',      -- 漫畫、輕小說、小說，其他是空字串
  restricted     boolean not null default false
);
revoke all on catalog_book from public, fuguruma_app;
grant select on catalog_book to fuguruma_app;

commit;
