-- API 專用帳號。必須用 SQL 建立：Neon 主控台建立的角色屬於 neon_superuser，可能繞過 RLS。
-- 執行前把密碼換掉，並且不要 commit 換過的版本。
create role fuguruma_app login password 'CHANGE_ME' nosuperuser nobypassrls nocreatedb nocreaterole;
grant usage on schema public to fuguruma_app;
grant select, insert, update, delete on all tables in schema public to fuguruma_app;
grant usage on all sequences in schema public to fuguruma_app;
-- 白名單只能由擁有者新增或刪除，API 只能更新登入資訊
revoke insert, update, delete on app_user from fuguruma_app;
grant update (google_sub, display_name) on app_user to fuguruma_app;
