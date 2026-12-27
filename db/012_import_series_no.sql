-- 匯入時一起寫入集數。Kobo 的書櫃有集數，讀墨沒有，沒有送就是空的。
-- 只多了 series_no，其他和 006 相同。只有新增的書會寫，重複匯入不會蓋掉自己改過的集數。
begin;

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
        insert into book (owner_id, isbn, title, publisher_name_id, series_id, series_no, pub_date, cover_url)
          values (me, v_isbn, it ->> 'title', v_pub, v_ser, (it ->> 'seriesNo')::numeric, coalesce(it ->> 'pubDate', ''), it ->> 'coverUrl') returning id into v_book;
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
