<h1 align="center">
  <img src="design/shuin/J4-half-wheel-logo.svg" width="128" height="128" alt=""><br><br>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="design/wordmark-centered-dark.svg">
    <img src="design/wordmark-centered-light.svg" width="400" alt="FUGURUMA 積ん読文車">
  </picture>
</h1>

A book catalogue for one person and their family and friends. Scan an ISBN with a phone to add a book. Several pen names can be marked as the same person, several publisher names as the same company, and publishers can belong to a group. Track reading status, link different editions of the same book, and import a Readmoo (讀墨), Kobo or Kindle library.

| Part | Technology | Location |
|---|---|---|
| Frontend | Vue 3, Vite, TypeScript, PWA | `web/`, deployed to Cloudflare Workers |
| Backend | .NET 10 Minimal API, EF Core | `src/`, deployed to Azure Container Apps |
| Database | Neon Postgres with RLS | `db/` |
| NCL bibliography | Read-only SQLite, bundled in the image | `tools/ncl/` |
| Publisher catalogue (城邦) | Private table, updated monthly | `tools/cite/` |

NCL is Taiwan's National Central Library (國家圖書館).

**Not deployed yet.** The build, integration tests and container image all pass locally. See [docs/status.md](docs/status.md) for progress and next steps, and [docs/decisions.md](docs/decisions.md) for the reasons behind the design.

The interface, code comments and workflow names are in Traditional Chinese.

## First-time setup

Replace every `<…>` below with your own value.

### 1. Check that it builds on your computer

```bash
dotnet build
dotnet run --project tests/Fuguruma.Core.Checks
cd web && npm ci && npm run build
```

### 2. Neon

Create a project in the Singapore region. In the SQL Editor, run `db/001_init.sql`, `db/002_app_role.sql` (replace the password in it first, and do not commit that change), `db/003_reading_and_editions.sql`, `db/004_series_tree.sql`, `db/005_tags_and_series_merge.sql`, `db/006_main_series.sql`, `db/007_copy_note.sql`, `db/008_groups_and_sharing.sql`, `db/009_books_without_series.sql`, `db/010_filter_by_sharing.sql`, `db/011_cover_per_copy.sql` and `db/012_import_series_no.sql`, `db/013_publisher_catalog.sql`, in that order. Then add yourself to the allowlist:

```sql
insert into app_user (email, is_admin) values ('<your Gmail, lowercase>', true);
-- Family and friends: insert into app_user (email, display_name) values ('<their Gmail, lowercase>', '<name>');
-- Without a name, the one from Google is used at the first sign-in. Everyone can change their own in 設定.
```

To let people see each other's books, put them in a group. One person can be in several groups. Nothing is visible to the group until its owner opens it in the app: everything by default (設定), or by series, author or single book.

```sql
insert into user_group (name) values ('<group name>');
insert into user_group_member (group_id, user_id)
  select g.id, u.id from user_group g, app_user u where g.name = '<group name>' and u.email in ('<Gmail>', '<Gmail>');
-- Take someone out, effective immediately:
delete from user_group_member where group_id = (select id from user_group where name = '<group name>')
  and user_id = (select id from app_user where email = '<Gmail>');
```

This is the connection string for the API. Use the **direct** host, without `-pooler` in its name. Otherwise data isolation breaks:

```
Host=<ep-xxx.ap-southeast-1.aws.neon.tech>;Database=<neondb>;Username=fuguruma_app;Password=<password>;SSL Mode=VerifyFull;Maximum Pool Size=5;Timeout=30
```

### 3. Cloudflare Workers

Create a Worker from this repo and name it `fuguruma`, the same as `name` in `web/wrangler.jsonc`. Set Root directory to `web`, Build command to `npm run build` and Deploy command to `npx wrangler deploy`. Note the site URL, for example `https://fuguruma.<account>.workers.dev`. Leave `API_ORIGIN` until step 5. Until then, `/api` returns 503.

### 4. Google

In Google Cloud Console, create an OAuth client of type "Web application" with the redirect URI `<site URL>/api/auth/callback`. In the same project, enable the Books API, create an API key and restrict it to the Books API.

Publish the OAuth consent screen to production. Do not leave it in "Testing". Use `<site URL>` as the home page and `<site URL>/privacy` as the privacy policy. The policy is `web/public/privacy.html`; if you run your own copy, change it to describe your setup.

### 5. Azure

```bash
RG=fuguruma; APP=fuguruma-api; REPO=<account>/<repo>
az group create -n $RG -l southeastasia
az containerapp env create -n fuguruma-env -g $RG -l southeastasia --logs-destination none
az containerapp create -n $APP -g $RG --environment fuguruma-env \
  --image mcr.microsoft.com/k8se/quickstart:latest --ingress external --target-port 8080 \
  --min-replicas 0 --max-replicas 1 --cpu 0.25 --memory 0.5Gi \
  --secrets db='<Neon connection string>' google='<Google client secret>' books='<Books API key>' \
  --env-vars ConnectionStrings__Db=secretref:db Google__ClientSecret=secretref:google GoogleBooks__ApiKey=secretref:books \
             Google__ClientId='<Google client ID>' PublicOrigin='<site URL>'
```

The images are public on GHCR, so Container Apps can pull them without signing in and no PAT is needed. Step 7 covers what to do if they were created as private.

Let GitHub Actions sign in to Azure with OIDC. Repos created after 2026-07-15 have numeric IDs in the OIDC subject, so ask GitHub for the exact prefix:

```bash
ID=$(az ad app create --display-name fuguruma-deploy --query appId -o tsv)
az ad sp create --id $ID
az role assignment create --assignee $ID --role Contributor --scope $(az group show -n $RG --query id -o tsv)
SUB=$(gh api repos/$REPO/actions/oidc/customization/sub --jq .sub_claim_prefix)
az ad app federated-credential create --id $ID --parameters "{\"name\":\"main\",\"issuer\":\"https://token.actions.githubusercontent.com\",\"subject\":\"$SUB:ref:refs/heads/main\",\"audiences\":[\"api://AzureADTokenExchange\"]}"
```

Go back to the Worker in Cloudflare. Under Settings → Variables and Secrets, add `API_ORIGIN` with the Container Apps URL, for example `https://fuguruma-api.xxx.southeastasia.azurecontainerapps.io`, then deploy. Do not add it under Settings → Build. Those variables exist only during the build, and `/api` keeps returning 503.

Finally, set a budget alert in Azure. It only sends a notification. It does not stop the service.

### 6. GitHub

Settings → Secrets and variables → Actions.

| Type | Name | Value |
|---|---|---|
| Variable | `AZURE_RESOURCE_GROUP`, `AZURE_CONTAINERAPP` | `fuguruma`, `fuguruma-api` |
| Secret | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | `$ID` from step 5, and the two values from `az account show` |
| Secret | `BACKUP_DATABASE_URL` | Direct URL of the Neon **owner** account (`postgresql://…`) |
| Secret | `BACKUP_PASSPHRASE` | A long passphrase of your choice, also stored elsewhere. Without it, backups cannot be decrypted |
| Secret | `GDRIVE_CLIENT_ID`, `GDRIVE_CLIENT_SECRET`, `GDRIVE_TOKEN` | See below |

For `GDRIVE_*`, enable the Drive API in the same Google project and create an OAuth client of type "Desktop app". Then run this on your own computer:

```bash
rclone authorize drive '<client ID>' '<client secret>' --drive-scope drive.file
```

Save the whole JSON it prints as `GDRIVE_TOKEN`.

### 7. Start using it

1. Before the first push, scan the git history with [gitleaks](https://github.com/gitleaks/gitleaks) and check that commits use your GitHub noreply email. Once public, this cannot be undone:

   ```bash
   gitleaks git --redact .
   git log --format='%ae %ce' | sort -u
   ```
2. Push to `main`. The "部署 API" (deploy API) workflow runs automatically. It needs the Azure settings from steps 5 and 6, and stops at the Azure sign-in without them.
3. If the run stops at "確認映像檔是公開的" (check that the image is public), the packages were created as private. On your GitHub profile, open Packages and make both `<repo>/api` and `<repo>/ncl` public: Package settings → Danger Zone → Change visibility → Public. This is needed only once, and **a public package cannot be made private again**. Then re-run the failed job.
4. Run the "更新國圖書目" (update NCL bibliography) workflow manually with `legacy_from` set to `202401`. It triggers another deployment when it finishes. It also stores the original files in the `Fuguruma/ncl` folder on Google Drive, using the `GDRIVE_*` secrets from step 6. If that fails, the data is still updated but the run is marked as failed.
5. On an iPhone, open the site URL in Safari, then Share → Add to Home Screen.

### Disabled schedules

GitHub disables schedules in a public repo after 60 days without activity. The monthly "更新國圖書目" workflow re-enables its own schedule and the backup schedule, so normally there is nothing to do.

If GitHub notifies you that a workflow was disabled, open it on the Actions page and choose Enable workflow. The NCL list only covers the last 12 months, so a long gap means missing data.

## Local development

```bash
cd src/Fuguruma.Api
dotnet user-secrets init
dotnet user-secrets set ConnectionStrings:Db '<connection string>'
dotnet user-secrets set Google:ClientId '<ID>'
dotnet user-secrets set Google:ClientSecret '<secret>'
dotnet run                 # http://localhost:5080
cd ../../web && npm run dev  # http://localhost:5173
```

Also add `http://localhost:5173/api/auth/callback` to the Google client's redirect URIs.

## Restoring a backup

```bash
gpg --decrypt fuguruma-….dump.gpg > db.dump
pg_restore --no-owner --dbname='<owner URL of the new database>' db.dump
```

`fuguruma_app` is a database role and is not part of the backup. Before restoring to a new Neon project, run the first statement of `db/002_app_role.sql` (`create role`). When restoring outside Neon, two errors saying that role `neon_superuser` does not exist are expected and harmless.

## Importing ebooks

The "匯入電子書" (import ebooks) page supports Readmoo, Kobo, Kindle US and Kindle Japan. Each needs a computer, and shows the books it found before saving. Kobo and Kindle were built from public documentation and have not been tried with a real library. See [docs/data-sources.md](docs/data-sources.md).

- **Kobo**: pick the desktop app's `Kobo.sqlite`. It is read in the browser and not uploaded.
- **Kindle**: a bookmarklet (`web/public/kindle-export.js`) on `read.amazon.com` or `read.amazon.co.jp` downloads the list as JSON. Amazon provides no ISBN, so matching with paper books is by title.

### Readmoo

Readmoo has no public export feature. The page provides a bookmarklet (`web/public/readmoo-export.js`). Run it on your library page while signed in. It reads the library cache that the Readmoo web app keeps in the browser and downloads it as JSON, which you then upload here.

- It does not read passwords or sign-in credentials, send requests, or touch book files.
- Imports can be repeated. Books are matched by Readmoo library ID, so there are no duplicates. Reading status only moves forward, never back.
- A book with the same ISBN as an existing one is added under that book.
- Readmoo's "abandoned" and "want to read" both count as unread. Borrowed books are not imported.
- This is an internal format of the Readmoo website, not a public interface. The bookmarklet may need changes after a redesign.

## Themes and assets

- There are five Japanese themes: 朱印 (default), 桜鼠, 利休, 柿渋 and 浅葱. Users switch on the settings page, and each device remembers its own choice. Light or dark mode follows the system unless the user picks one there.
- Colors are defined in `design/scripts/themes.py`. Running `build_assets.py` generates `web/src/palettes.css`. A new theme must also be registered in `web/src/theme.ts`.
- The home screen icon is always 朱印, because iOS does not update an icon once it is on the home screen.
- The logo, library seal, spare motifs, wordmark and exploration material are in [design/](design/README.md).

## Design highlights

- **Aliases never change the original data.** A book links to the name printed on it, and that name links to the real person or publisher. Removing the mapping restores the original state.
- **Mappings made by an administrator are the default for everyone.** Mappings made by other users affect only themselves. Only administrators can set publisher groups.
- **Reading status belongs to the work.** Paper, ebook, old and new editions of one book share a `work`. Linking keeps the furthest progress, and after a split each keeps its own. The system only suggests possible matches and never merges them automatically.
- **Data isolation has two layers**: EF Core query filters and Postgres RLS. `db/tests/` checks this before every deployment.
- **The database schema is managed as SQL files**, not EF migrations, because RLS, views and search functions need SQL anyway. To change the schema, add `004_….sql` and update `Entities.cs` to match.
- **Series are only suggested.** The names come from the volume number in the title and from the library's series field, which is often just a publisher's label. The user taps one to fill it in.
- **The NCL list only covers the last 12 months**, and the other two datasets show only their latest file, so each month is added to the existing data. The original files are kept on Google Drive. To rebuild everything from them, run "更新國圖書目" with `rebuild` checked.

## Data sources

National Central Library, "[臺灣出版新書預告書訊](https://data.gov.tw/dataset/6730)" (upcoming books published in Taiwan), "[全國圖書書目資訊網(NBINet)](https://data.gov.tw/dataset/7502)" (union catalogue) and "[國家圖書館館藏書目資訊](https://data.gov.tw/dataset/27311)" (NCL holdings), used under the Open Government Data License, version 1.0 (政府資料開放授權條款第 1 版). Google Books and Open Library are also used. The images on GHCR contain processed NCL data, which stays under that license and is not covered by the MIT license below.

## License

The code is licensed under [MIT](LICENSE). The following are **not** covered by MIT, and all rights are reserved:

- Everything under `design/`, including the generator scripts
- App icons: `icon.svg` and all `.png` files in `web/public/`
- Logo, library seal and wordmark graphics in the code: `AppLogo.vue`, `LibrarySeal.vue` and `Wordmark.vue` in `web/src/components/`
- The names "FUGURUMA" and "積ん読文車"

If you publish your own version, replace the names and these graphics.
