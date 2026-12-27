# FUGURUMA 積ん読文車

A book catalogue for one person and a few family members and friends. Books are added by scanning ISBNs on an iPhone. Supports author aliases, publisher aliases and groups, nested series, tags, editions of the same book, reading status and importing from Readmoo (讀墨), Kobo and Kindle.

Development happens on Windows and the main target device is an iPhone. The layout also supports iPad and desktop. The repo is public. See [README.md](README.md#license) for what the license covers.

## Current state

The site is live. Pushing to `main` deploys the frontend, and the API too when its files change. The database is backed up to Google Drive every week.

Follow the order in [docs/status.md](docs/status.md) for next steps. Do not assume something works unless it is listed there under "Verified".

## Documents

| Looking for | See |
|---|---|
| Why it is designed this way, what was rejected | [docs/decisions.md](docs/decisions.md) |
| What is verified, known issues, next steps | [docs/status.md](docs/status.md) |
| Formats and limits of NCL, Google Books, Readmoo and other sources | [docs/data-sources.md](docs/data-sources.md) |
| Deployment and first-time setup | [README.md](README.md) |
| Logo, colors, wordmark, generator scripts | [design/README.md](design/README.md) |

NCL is Taiwan's National Central Library (國家圖書館).

When a decision changes, update `docs/decisions.md` in the same change. When something is finished or verified, update `docs/status.md`.

## Commands

```
dotnet build
dotnet run --project tests/Fuguruma.Core.Checks      # ISBN and author field parsing
dotnet run --project tests/Fuguruma.Api.Tests       # API integration tests, needs the local database below
cd web && npm ci && npm run build                    # includes type checking
cd web && python tests/smoke.py                      # whole-frontend test, requirements in the file header
cd tools/ncl && python -m unittest test_build_ncl
cd tools/cite && python -m unittest test_build_cite
```

Local database and tests (run in PowerShell, because Git Bash rewrites paths such as `/db`):

```powershell
docker run -d --name fuguruma-db -e POSTGRES_PASSWORD=test -p 5432:5432 postgres:17-alpine
docker cp db fuguruma-db:/db
docker exec fuguruma-db sh -c "cd /db && psql -U postgres -v ON_ERROR_STOP=1 -q -f 001_init.sql -f 002_app_role.sql -f 003_reading_and_editions.sql -f 004_series_tree.sql -f 005_tags_and_series_merge.sql -f 006_main_series.sql -f 007_copy_note.sql -f 008_groups_and_sharing.sql -f 009_books_without_series.sql -f 010_filter_by_sharing.sql -f 011_cover_per_copy.sql -f 012_import_series_no.sql -f 013_publisher_catalog.sql -f tests/rls_and_search.sql"
```

The test file rolls back at the end and leaves an empty schema. The API integration tests create and drop their own temporary database, but leave the `fuguruma_app` role behind. If they run first, `002` above fails because the role already exists. Local connection string for the API: `Host=localhost;Database=postgres;Username=fuguruma_app;Password=CHANGE_ME`. Always use `fuguruma_app`. Connecting as `postgres` bypasses RLS and hides isolation bugs.

On Windows, run the README's `bash` blocks in Git Bash or WSL.

## Structure

```
db/                    SQL schema, run in numeric order; db/tests/ has RLS and search tests
src/Fuguruma.Core/     pure logic: ISBN, author field parsing
src/Fuguruma.Api/      Minimal API. Endpoints/, Lookup/ (bibliographic lookup), Auth/, Data/
tests/                 Core.Checks is pure logic; Api.Tests are integration tests on real Postgres
tools/ncl/             NCL CSV → read-only SQLite
tools/cite/            城邦 catalogue → private table `catalog_book`
web/                   Vue 3 PWA; worker.ts is the /api proxy on Cloudflare Workers
design/                assets, exploration records, generator scripts
.github/workflows/     deploy, ncl-monthly, cite-monthly, backup
```

## Rules that must not be broken

- **Use Neon's direct host, never `-pooler`.** RLS depends on the session setting `app.user_id` (`TenantInterceptor`), which connection pooling breaks.
- **Create the API's database role with SQL** (`002`). Roles created in the Neon console may bypass RLS.
- **Never edit SQL files that have been applied to the production database** (currently `001` to `013`). Add `014_….sql` instead. Column changes must also be made in `Entities.cs`. Add new files to the test command in `deploy.yml` too. Deployment does not apply SQL automatically, so run it by hand.
- **Every user data table needs `owner_id`, an RLS policy and an EF query filter.** Foreign keys must match on `owner_id` as well, because foreign key checks themselves are not subject to RLS.
- **Other people's books are only read through the `security definer` functions in `008`, `010` and `011`.** They bypass RLS, so each one must check membership and sharing itself (`shared_works()`), be revoked from `public`, and never write another user's rows. Do not loosen the RLS policies instead.
- **The 城邦 catalogue is not open data.** Keep it in the private database only, never in git, images, artifacts or logs.
- **Never overwrite the author or publisher name printed on a book.** An alias is a "name → real entity" mapping, and removing it restores the original state.
- **The health check must not touch the database.** Otherwise Neon never suspends and the free hours run out.
- **Do not add resident background work** (Hangfire, timer polling). The container scales to zero. Schedules belong in GitHub Actions.
- **Only suggest editions of the same book. Never merge them automatically.**
- **The repo, Actions logs and GHCR images are all public.** Keep secrets, emails, connection hosts, database backups, and personal information about the owner, family and friends out of git (including docs and commit messages), logs, artifacts and images. Use fake test data.
- **Scan with `gitleaks git --redact` before pushing.** This is mandatory before the first push. Commit with a GitHub noreply email.
- **Workflows must not use `pull_request_target`** or expose secrets to external PRs.
- **Do not remove the `keepalive` job in `ncl-monthly.yml`.** Schedules in a public repo are disabled after 60 days without activity. Add any new scheduled workflow to its list.
- **Pin third-party Actions to a commit SHA** and give `permissions` the minimum.
- **Keep `run_worker_first` for `/api/*` in `web/wrangler.jsonc`.** Without it, opening an `/api/` URL directly returns the home page, which breaks the Google sign-in callback.
- **The barcode scanner wasm is served from this site**, never loaded from a CDN.
- **`web/src/palettes.css` is generated.** Edit `design/scripts/themes.py`, then run `build_assets.py`.

## Conventions

- Interface text and code comments are in Traditional Chinese with Taiwanese usage. Documents are in English. Japanese proper nouns (theme names, subtitle) use Japanese kanji, with `lang="ja"`.
- Commit messages are in English: a title with a prefix such as `feat:`, `fix:`, `doc:` or `test:`, and a body of short bullet phrases.
- Reply in Traditional Chinese, concisely, conclusion first. Say plainly what has not been tested.
- Comments only explain why. Do not add unused abstractions or packages. Not using Pinia is deliberate.
- The database uses snake_case and C# uses PascalCase, converted in `AppDb.OnModelCreating`. SQL functions return `"PascalCase"` columns that map directly to `SqlQuery<T>`.
- Warnings are treated as build errors, except NuGet vulnerability notices.
