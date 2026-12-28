# Status and next steps

Last updated: 2026-12-28. Update this file whenever something is finished or verified.

## Verified

| Item | How it was verified |
|---|---|
| ISBN validation, author field parsing | `tests/Fuguruma.Core.Checks`, real .NET 10 SDK |
| Comparing titles from the NCL file with titles in a library | `tests/Fuguruma.Core.Checks`, and a local comparison of the full NCL file with a real library on 2026-12-27: the matches looked at were the same volume |
| Backend build | Real NuGet packages, 0 warnings and 0 errors in both Debug and Release |
| Every API endpoint, EF Core queries, isolation between two users, connection reuse | `tests/Fuguruma.Api.Tests`, real Postgres 17 and 18, connected as `fuguruma_app`, run on both Windows and Linux. The tests fail when RLS, `TenantInterceptor` or the administrator check is deliberately removed |
| Google sign-in allowlist, account binding, staying signed in after a restart | Same as above, **with fake Google responses** |
| API image | Run locally with 0.25 vCPU and 512 MB, ready in about 2 seconds. NCL lookup, adding a book and listing books all work when signed in |
| Database schema, alias, group, nested series, tag and copy note search, merging series, user isolation, linking and splitting editions, import | Real Postgres 16, 17 and 18, `db/tests/` |
| Upgrading a database with existing data to 003 | Real Postgres 16, with an owner that is not a superuser |
| Upgrading existing nested series to 006 | Real Postgres 16, 17 and 18, two users and four levels: every book stays in its series and none ends up in a main series |
| Upgrading a database with an existing book to 007 | Real Postgres 16, 17 and 18: the copy gets an empty note, `fuguruma_app` can write and search it |
| Running the previous API version on a newer database | Its own integration tests with 004, then 005, 007, 008, 009, 010, 011 and 012 added. The only difference with 011 is the intended one, which cover the list shows. So all of them can be applied before deploying |
| Groups and sharing: several groups per person, order of the settings, no access outside the group, no writes to others' books, paging own and shared books together, title aliases, uploaded covers per edition and copy, changing the display name | `db/tests/` on Postgres 16, 17 and 18, also with an owner that is not a superuser, and `tests/Fuguruma.Api.Tests`. Searching 4,000 open books of others takes about 70 ms on the development machine |
| Upgrading a database with existing books to 008 | Real Postgres 18: books, copies, works and series unchanged, nothing open |
| Waiting screen while the API is older than the site | Seen by the owner during the deployment on 2026-12-26 |
| Opening the 整理 editors from book details, and going back to the book with the swipe gesture | Tried by the owner on a real iPhone on 2026-12-27 |
| NCL import tool | Unit tests with handmade CSV files, plus the real run below |
| Frontend: scanning, adding, nested series view, book details and editing, tags, status, editions, aliases, publisher groups and series groups with editing, merging series, import, themes, light and dark setting, 320px layout, tablet and desktop layouts from 700 to 2560px, cover grid, keyboard shortcuts, loading indicators, loading more on scroll, floating search and filters on phones, typed aliases, install guide, waiting screen while the API is older, opening the 整理 editors from book details, filtering by 開放, checking for duplicates by ISBN and title, a cover for each edition and copy, title aliases and name completion when adding a book | `web/tests/smoke.py`, **with a simulated camera and fake API**. The tablet and desktop part was also run in Playwright's WebKit |
| Readmoo export → import | **Simulated data**, 1,200 books, no duplicates on repeated import |
| Kobo and Kindle (US and Japan) import | **Made-up Kobo file and Kindle responses** in `web/tests/smoke.py`, Chromium and WebKit, 2026-12-27. API and series number: `tests/Fuguruma.Api.Tests` and `db/tests/`, Postgres 16, 17 and 18 |
| Backup: export, encrypt, decrypt, restore | A production backup downloaded from Google Drive was decrypted and restored to an empty Postgres 18 on 2026-12-26. Row counts of all 17 tables matched production, and as `fuguruma_app` only the owner sees the books |
| Neon production database | 001, 002 and 003 applied on 2026-12-23, Postgres 18, administrator added. 004, 005 and 006 applied on 2026-12-24 with no book, copy or series assignment changed. 007 applied on 2026-12-26, all copies unchanged with an empty note. 008 applied on 2026-12-26, every existing table unchanged and nothing open to a group. 009, 010 and 011 applied on 2026-12-27, all existing data and every cover in the list unchanged. 012 applied the same day, all tables unchanged. Checked over a direct connection as `fuguruma_app`: other users and signed-out sessions see no books; writing as someone else, adding to the allowlist, self-promotion to administrator, reading or joining groups and calling `work_sharing()` directly are all blocked 013 applied on 2026-12-28, every existing table unchanged, `fuguruma_app` can read `catalog_book` but not write it |
| Production site: Cloudflare Worker, Azure Container Apps, Neon | Set up by hand on 2026-12-24. The API answers through the Worker, signed-out requests get 401, and the administrator signed in with a real Google account. Container Apps pulled the public GHCR image without signing in. The owner also imported a real Readmoo library there. The owner looked up two books there on 2026-12-26: Google Books answered, one book was not found and one had no publisher, which led to the lookup changes in `WebSources.cs` |
| `deploy.yml` | Full run on GitHub, 2026-12-24: tests, images, Azure sign-in through OIDC, and the new revision starts |
| `/api` proxy in `web/worker.ts` | Run locally with `wrangler dev` in front of the real API: JSON, POST, the sign-in redirect, the callback as a page navigation, and the home page for other paths |
| `ncl-monthly.yml` | First run on GitHub, 2026-12-24, with `legacy_from=202401`: every month from 202401 to 202611 downloaded, 181,396 records, 22.2 MB. On 2026-12-26 with NBINet 2026 Q3 and the 2024 holdings: 37 original files stored on Google Drive and compared (`rclone check`, 0 differences), 215,811 books, 25.5 MB. A `rebuild` from Google Drive the same day gave exactly the same 215,811 rows. Run with `rebuild` on 2026-12-28 for the new columns: 215,811 books before and after, 27.1 MB |
| `cite-monthly.yml` | First run on GitHub, 2026-12-28: 21,466 books written to production, only counts in the log. Repeated loads, changed rows and a file that is too small were tested locally on Postgres 18. The first scheduled run is due on 2027-01-11 |
| `backup.yml` | First run on GitHub, 2026-12-25: export of the production database, encryption and upload to Google Drive all succeeded, and the log shows no connection details. First scheduled run, 2026-12-27: every step succeeded on the schema with `008` and `009`, but GitHub started it 3 h 18 min late (06:59 instead of 03:41 Taiwan time) |
| No secrets in the first push | gitleaks 8.30.1 on the full git history (7 commits), 2026-12-24 |

## Never verified

- [ ] The list of missing translators (補譯者) on the live site. Measured on 2026-12-28 with the owner's 953 books and the real NCL and 城邦 files, without writing anything: 888 have no translator, 60 match by ISBN, 1 by title and volume, 382 are guesses from other volumes. The matches were read through by hand. Writing is covered by tests with fake data only
- [ ] Adding a book on the live site with the new data: original title, suggested tag, 限制級, binding, and the translator from the previous volume. Covered by tests with fake data only
- [ ] Whether the Google Drive authorization lasts beyond 7 days (it expires if the consent screen is still in "Testing"). Check the scheduled backup of 2027-01-03. The schedule itself works, see above
- [ ] Taking a cover photo on a real iPhone, and the 2K layout on a real screen
- [ ] Groups with two real accounts. Only one person uses the production site so far, so sharing is covered by tests only
- [ ] 檢查重複 with a real iPhone camera in a bookshop
- [ ] Whether Google Books titles include the volume number (fake responses only; the public API answered 429 without a key)
- [ ] Author and publisher completion on a real iPhone keyboard. Playwright only checks the list of suggestions, not how iOS shows it
- [ ] Importing a real Kobo or Kindle library. The owner uses neither, so a family member has to try it. If books are missing or wrong, ask for the text from 「複製檢查資訊」, never for the Kobo file
- [ ] The install steps in settings on a real iPhone and Android phone. The drawings follow published descriptions
- [ ] An NCL update without code changes reaching the running container (image tags now differ on every deployment)
- [ ] Whether `keepalive` keeps schedules enabled beyond 60 days (not covered by GitHub's docs, only known after 60 days without commits)
- [ ] Looking up books with a real Google Books key through Dynamic Links and `volumes/{id}` (covered by tests with fake responses only)
- [ ] Delivery of the Azure budget alert
- [ ] A real iPhone camera, and Google sign-in after adding to the home screen
- [ ] The tablet layout on a real iPad
- [ ] Adding books with a real USB barcode scanner
- [ ] The cover grid with real covers from other sites
- [ ] ISBN hit rate

## Next steps

Work in order. Do not continue until the previous step passes.

1. ~~Build~~: done
2. ~~API integration tests~~: done, `tests/Fuguruma.Api.Tests`, added to `deploy.yml`
3. ~~Container image~~: done. To repeat it locally:

```
python tools/ncl/build_ncl.py --out tools/ncl/ncl.db --empty
docker build -t ncl-local tools/ncl
docker build --build-arg NCL_IMAGE=ncl-local -t fuguruma-api .
```

### 4. Deploy

Follow `README.md`. **Steps 2 to 6 of the README are done.** The site is online and `deploy.yml` updates the API. It runs only when a push changes the paths listed in the file. The database is backed up every week. "更新國圖書目" (update NCL bibliography) has run once and runs monthly from now on.

### 5. Test on a real device

iPhone: scan in Safari, add to the home screen, sign in after opening from the home screen, then close and reopen to check it is still signed in.

### 6. Measure the hit rate with 20 books

Include new, old and translated books, comics and foreign-language books. The result sets the next priority:

| Result | Do first |
|---|---|
| Most old books are not found | NBINet live lookup, if NCL allows it |
| Found, but the data often needs correcting | Better sources, or editing several books at once |
| An Excel list already exists | CSV import |

### 7. ~~Import a real Readmoo library once~~: done, 2026-12-24

Still open: check Readmoo's terms of service for restrictions.

## Features not built yet

- Tagging or editing several books at once
- CSV import and export
- Covers in the library list (`cover_url` is stored; the list shows a colored spine instead)
- NBINet live lookup, Wikidata, NDL (see [data-sources.md](data-sources.md))
- An interface for managing the allowlist and groups of family and friends (SQL for now)
- Syncing the theme across devices
- A line of Chinese on the sign-in page for people who do not read Japanese (optional)

## Known issues and limits

- **After removing a user, their existing sign-in still works.** The cookie lasts up to 60 days and is extended by use, and `app_user` is not checked again. Their books are deleted with the account and they cannot see anyone else's, but they can still look up ISBNs and see the shared author and publisher lists. Changing administrator status also takes effect only after signing in again. Suggested fix: check periodically in `OnValidatePrincipal`.
- **"取消對應" returns a regular user to the shared default.** To leave a shared mapping, they open the person or publisher and remove the name there.
- **Scanning an ISBN that already exists only adds a copy.** Changes to the title, series or status in the form are not saved. Use 編輯 on the details page instead.
- **Names in `person` and `publisher` have no unique constraint**, so two people with the same name can be created.
- **`db/*.sql` is not applied to the production database automatically.** Run it by hand before deploying.
- **Deleting the API image in use on GHCR takes the site down**, because the container pulls it again when it wakes from zero.
- **The container prints `Cannot load library libgssapi_krb5.so.2` at startup.** This does not affect connections. The slim image has no Kerberos, so Npgsql falls back to a normal connection.
- **Search has no index** and compares row by row with `position()`. A few thousand books per person is fine. Consider `pg_trgm` at around ten thousand, though it does not help with queries shorter than 3 characters.
- Scanning was tested with clean barcode images, not with glare, curved surfaces or low light.
