# Decision record

Compiled from discussions on 2026-12-23. Free quotas, prices and support periods were looked up that day. **Check them again before basing a decision on them.**

Meaning of "Decided by":

- **Owner**: explicitly decided
- **Default**: follows a recommendation that has not been explicitly confirmed. Free to change

## Summary

| Item | Decision | Decided by |
|---|---|---|
| Build or use an existing system | Build | Owner |
| Users | The owner and a few family members and friends | Owner |
| Backend | .NET ecosystem | Owner |
| Frontend | Vue | Owner |
| Hosting | Free | Owner |
| NCL bibliography | Built into a read-only SQLite file by GitHub Actions, bundled in the image | Owner |
| Name | Fuguruma for the repo and namespace | Owner |
| Title | Main title FUGURUMA, subtitle 積ん読文車 | Owner |
| Reading status | Finished, reading, unread | Owner |
| Linking editions of the same book | Yes | Owner |
| Colors | 朱印 as the main theme, four other Japanese palettes to switch to | Owner |
| Logo | J4 half-submerged wheel (片輪車); J1, J2 and J3 kept as assets | Owner |
| Database | Neon Postgres | Owner |
| Public or private repo | Public | Owner |
| License | MIT for code only; excludes `design/`, app icons and the name | Owner |
| GHCR images | Public | Owner |
| Language of documents and commit messages | English; interface and code comments stay in Traditional Chinese | Owner |
| Backend version and framework | .NET 10, Minimal API, EF Core | Default |
| Backend hosting | Azure Container Apps | Default |
| Frontend hosting | Cloudflare Workers with static assets | Owner |
| Sign-in | Google sign-in + email allowlist | Default |
| Wordmark font | Zen Antique | Default |

NCL is Taiwan's National Central Library (國家圖書館).

## Requirements and choice of system

Original requirements: list and search both paper books and ebooks; authors, publishers and series; ISBN scanning by phone; marking different publisher names as the same company; publisher groups; marking several author names as the same person. Added later: reading status, edition linking and Readmoo import.

### No existing system

None of the systems examined meets all of these. The biggest gap is publisher groups.

| System | Why not |
|---|---|
| CLZ Books | Aliases can only be "merged", which loses the name printed on the book; no group feature found |
| mybibli | Docs mention only USB scanners, and no aliases |
| Koha | Built for libraries, too heavy |
| Memento Database | The earliest suggestion. Tables can be related freely, but the free version is limited, so building our own won |
| Pinakes (fabiodalez-dev) | Open source, with series, ebooks and publisher merging; no Chinese interface |

**An alias is not a merge.** The whole data model starts from this.

## Technology stack

### Backend: .NET 10, not .NET 11

Both are supported until 2028-11-14 (10 is LTS, 11 is STS). .NET 10 was chosen because its packages are more mature.

### Data access: EF Core plus handwritten SQL files

The schema is managed in `db/*.sql`, not EF migrations. RLS, views and search functions need SQL anyway, and managing the schema in two places invites inconsistency. The cost is keeping `Entities.cs` in sync by hand.

Complex logic (search, import, edition linking) lives in Postgres functions. Importing 1,200 books takes about 0.3 seconds in one transaction.

### Frontend: a PWA with Vue 3 + Vite + TypeScript

- Also considered: React, Blazor WASM (large first load, and scanning still needs JS) and .NET MAUI (keeping it on an iPhone long-term requires the annual Apple developer fee). Vue was chosen.
- A PWA needs no app store release.
- **A new version is announced, not applied silently.** The service worker updates in the background, but an open page keeps running the old code. `update.ts` checks for updates whenever the app returns to the foreground and shows a 有新版本 button. It does not reload by itself, because that would discard a half-filled form.
- Pinia was planned, but there turned out to be very little shared state, so it was not added.

### Layout: three window widths, plus 2K

The layout follows the window width, not the device, so iPad split view and small desktop windows also work. The limits are in both `layout.ts` and `style.css` and must match.

| Width | Navigation | Book details and editing | Settings | Series view |
|---|---|---|---|---|
| Below 700px (phones) | Bottom bar | Full page | Page | Nested folds |
| 700 to 1099px (iPad portrait) | Icons on the left | Panel sliding in from the right | Panel from the left | Nested folds |
| 1100px and up (iPad landscape, desktop) | Icons on the left, one line each from 1400px | Fixed right column, the list stays usable | Panel from the left | Tree, books and details side by side |

From 2000px (a 2K screen at up to 125% scaling) the design is the same as 1100px and up, but lists use the full width and put several entries in each row. This is only CSS, so `layout.ts` does not know about it.

- 整理 uses the same right column for the picked names and for editing a group. Adding and importing are two columns from 1100px.
- Book details open the 整理 editor of an author, publisher, group or series on top, always as a modal, so closing it returns to the book. It is in the URL (`edit`, `name`, `up`), because on phones people close a layer with the back gesture. The buttons are hidden while a book is being edited, and on books of other people.
- `FullPage` is one `<dialog>` for all three. Changing the width only changes how it is shown, so rotating an iPad does not lose a half-edited book.
- Leaving unsaved edits asks first (`unsaved.ts`). Each form registers whether it has changes, and route guards and the lists beside the form call `mayLeave`.
- With a mouse and at least 700px, 掃描 becomes 新增: it starts with the ISBN field and opens the camera only on request. A USB barcode scanner that types like a keyboard should work there.
- **檢查重複 (`/scan?check=1`) is read-only** and keeps its results on screen only. It searches one's own books and the group's open ones by ISBN. Without an own match it asks `/similar/{isbn}`, which takes the title from the NCL file in the image and looks for the same title and volume (`TitleText`), because paper and ebook editions have different ISBNs. When the NCL file does not have the book, the normal lookup is used (cache, Google Books, Open Library); an ISBN that NCL knows never leaves the server. If the title found has no volume number, the volumes already owned under the same name are listed instead of guessing. A title match is only reported as possible, with the title shown, and nothing is linked. Known limit, stated on the screen: books no source knows are only compared by ISBN.
- The cover grid is optional and remembered on the device. Books without a cover, or whose cover fails to load, show the title on a plain cover.
- Shortcuts: `/` search, arrow keys change the open book, `Esc` closes the right column.
- Settings is a panel so that the library stays visible while changing the theme.
- Every API call goes through `track` (`loading.ts`), which shows one bar at the top of the screen. Calls that finish within 0.15 seconds show nothing.
- The library loads the next 50 books when scrolled near the end, at every width. A failed load stops there and leaves the button for retrying.
- On phones the library's search, status and filters scroll away with the page and float at the top after scrolling back 48px (`floating.ts`). They are the same elements made sticky, not a copy. The filters open over the list instead of pushing it down, so opening them while floating does not move the list. The list or cover button is in this row on phones.
- Buttons keep their touch size at every width, because an iPad in landscape gets the widest layout.
- Rejected: a top navigation bar (uses up height), filters in a left column (too cramped next to the details column), and a centered details window (covers the list).
- Not done: a table with sortable columns and editing several books at once. Both need API changes.

### Scanning: `barcode-detector`

As of 27.2, iOS Safari still disables the native `BarcodeDetector` by default, so a replacement package based on ZXing WASM is used. The wasm is served from this site and does not depend on a CDN. Only barcodes starting with 978 or 979 with a valid check digit are accepted, so the price barcode next to the ISBN is ignored.

### Frontend and backend domains: a Cloudflare Worker proxies `/api`

Safari blocks third-party cookies, so sign-in fails when the frontend and backend are on different domains. With the proxy, the browser sees only one domain. The backend uses `PublicOrigin` to restore the public URL, which keeps Google's `redirect_uri` correct.

The plan was a Pages Function. The site was created as a Worker instead, where `functions/` is ignored, so the proxy moved to `web/worker.ts`. `API_ORIGIN` is set in the Cloudflare dashboard to keep the host out of git, and `keep_vars` stops deployments from deleting it.

### Sign-in

Google sign-in, with the `app_user` table as the allowlist. The first sign-in binds the Google account ID. After that, only the ID counts, not the email.

Cookie keys are stored in Postgres. The container scales to zero, and without stored keys everyone would be signed out each time it wakes.

## Database: Neon, not Azure SQL

Azure SQL was considered for its larger free storage. The conclusion: **storage is not the bottleneck, compute hours are**.

| | Neon | Azure SQL |
|---|---|---|
| Free storage | 1 GB | 32 GB |
| Monthly uptime at the smallest size | 400 hours (0.25 CU) | About 55 hours (0.5 vCore) |
| Idle time before suspending | 5 minutes | Fixed at 15 minutes on the free offer, and still billed |
| 10-minute sessions per day for everyone combined, with no overlap | About 53 | About 4 |
| When the quota runs out | Stops until the next cycle, no charge | Stops until next month, or switches to paid |

- Compute is fixed at 0.25 CU with no autoscaling. Neon's default maximum of 2 CU would use up the free hours faster.
- Storage needs: user data is about 1 KB per book. Five people with 2,000 books each come to about 10 MB.
- Supabase's free plan pauses after 7 idle days and must be resumed by hand, so it was ruled out.
- Neon's free plan can only restore changes from the last 6 hours, so there is a separate weekly backup.
- **When to switch to Azure SQL**: if T-SQL, SSMS or Managed Identity is wanted and use is very sporadic. But much of the logic is now in Postgres functions and RLS, so switching means a rewrite, not just a different provider.

Sources: [Neon plans](https://neon.com/docs/introduction/plans), [Azure SQL free offer](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer?view=azuresql)

### Google Drive and Sheets

Both were evaluated as a database.

- **Drive**: only whole files can be accessed, with no indexes, SQL or transactions. **Used for backups.**
- **Sheets**: no row-level permissions, a limit on reads per minute (300 for the whole project), and relations must be assembled by hand. The core need is relational queries, so it is a poor fit.
- Service accounts have no storage quota on a personal Drive, so backups use the owner's own OAuth, limited to `drive.file`.
- While an OAuth app is in "Testing", its refresh token expires after 7 days, so it must be published to production.

## NCL bibliography as SQLite

- Trimmed to 5 fields and looked up only by ISBN, 143,000 records come to an estimated 28 MB. Search indexes on title, author and publisher would bring it to about 167 MB (simulated data, Postgres 16). Scanning does not need search, so they are not built.
- Bundled in the image, so lookups use none of Neon's storage or hours.
- Built as a separate data image placed below the application layer, so ordinary code changes do not upload it again.
- Each month is added to the previous version, because the source lists only the last 12 months. See [data-sources.md](data-sources.md) for details.
- Original files go to Google Drive before they are merged, because only the merged result was kept until 2026-12-26 and a field left out then could never be added later. The monthly update still builds on the previous version, not on Drive, so an expired Drive authorization does not stop it. The run is marked as failed instead, so that the owner is notified.
- Series from the library data are suggestions, not prefilled. Most are publisher's labels and would fill the owner's series list with names like "輕小說".

## Publisher catalogue in Postgres

- **城邦's catalogue is in a Neon table, not in `ncl.db`.** The API image is public and the catalogue is not open data. In the database only signed-in users can look up a book.
- **`catalog_book` has no `owner_id` and no RLS**, because it is not user data. `fuguruma_app` can only read it. The monthly workflow writes as the database owner.
- **The monthly update writes changed rows only and never deletes**, so Neon's history stays small and books that go out of print stay available. It stops when the file is more than 20% smaller than the table.
- **Not in the weekly backup**, because it can be downloaded again.
- **Category, rating and binding are only suggested.** The original title is filled in as an alias, which the user can remove. Rejected: setting 不開放 for 限制級 automatically, because sharing is the user's decision.
- **A role from a later source only adds translators and illustrators.** Its authors are ignored, because the same person is often written differently and would appear twice.

## Translator from the previous volume

- **When a new book gets a series and has no translator, the form takes the translator of the closest earlier volume** in the user's own library (`/api/series/translators`). Most older comics have no other source.
- It is filled in, not only suggested, and the form says which volume it came from. Changing the series takes it out again. Once the user edits or removes it, the form leaves the authors alone.
- **Only while adding, never when editing**, so that an existing book does not change unnoticed. Only the exact series or its alias counts, not a main series, because parts of a main series often have different translators.

## Translators for existing books

- **A list to confirm, never written automatically** (整理 → 作者 → 替書補上譯者, also offered after an import that added books). Three groups: same ISBN (ticked beforehand), same title and volume, and a guess from another volume of the series. Books that already have a translator are not touched.
- **Matching is in `TranslatorMatch` (Core) and runs when the page opens.** It reads the NCL file, the 城邦 catalogue and the user's own books. Nothing is stored, so there is no table and no background work. It takes about 4 seconds with the production limits (0.25 CPU, 512 MB).
- **A novel and its comic often share a title but not a translator.** The comic artist decides: if the user's book does not list the artist, it is treated as the novel. Without this rule nearly every match by title and volume was wrong in the owner's library.
- **Another publisher does not count**, because it usually means another translation.
- Known limit: a suggestion the user does not want is listed again next time.

## Deployment

### Azure Container Apps

The free quota is 180,000 vCPU-seconds and 2 million requests per month, or about 200 hours at 0.25 vCPU. **Going over costs money**, so `max-replicas=1` and a budget alert are set. The alert only notifies and does not stop anything.

Not chosen: Render takes about 1 minute to wake. An Oracle Cloud VM does not sleep but must be maintained, and may be reclaimed when idle. Cloud Run is comparable, with no clear advantage.

Images are on GHCR, because Azure Container Registry is free for only 12 months.

### GitHub: public repo

The original plan was private. It changed to public on 2026-12-23, before the first push, so there was no old history to clean.

- Going public cannot be undone. So `gitleaks` runs before the first push, the docs contain no personal information, and commits use a noreply email.
- **Actions logs are public too.** Backups are not stored as artifacts, connection details are not printed, and `pull_request_target` is not used.
- Public repos use no Actions minutes on standard runners.
- Secrets stay as repository secrets, and Azure trusts only `main` through OIDC. Branch protection and Environments are also available on public repos and can be added when needed.

**License.** `LICENSE` keeps the original MIT text so that GitHub recognizes it. The exclusions are listed in `README.md` and `design/README.md`. `design/scripts/` is excluded as well. The `web/src/palettes.css` it generates is part of the code and is covered by MIT.

**Public images.** With no PAT, an expired PAT can no longer stop the container from waking from zero. The images contain only compiled code and NCL open data. Settings and secrets all come from Container Apps. GitHub's docs say new GHCR packages are private by default and can only be changed on the website. In practice both packages were public from the first push. Because this cannot be relied on, `deploy.yml` checks that the image can be pulled without signing in before it updates Azure. A public package cannot be made private again.

**Schedules disabled after 60 days.** GitHub disables schedules in a public repo after 60 days without activity. Backups would stop, and NCL data would have gaps after more than 12 months. So `ncl-monthly.yml` re-enables both schedules every month through the official API:

- It is a separate job, so it runs even if the NCL update fails. Running monthly gives at least one chance in every 60 days.
- **GitHub's docs do not say that this resets the timer.** The basis is [gh-workflow-keepalive](https://github.com/liskin/gh-workflow-keepalive), which does the same. If it does not work, trigger the workflows on a schedule from outside the repo.
- No automatic empty commits, because they clutter the history and need `contents: write`.
- No third-party action, because it is a single API call. Another common one, `keepalive-workflow`, has been blocked by GitHub for violating its terms of service.

Sources: [Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions), [Packages billing](https://docs.github.com/en/billing/concepts/product-billing/github-packages), [package visibility](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility), [disabled schedules](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/disable-and-enable-workflows)

## Data model

```
book ─ book_author ─ author_name ─ person
  ├── publisher_name ─ publisher ─ publisher_group
  ├── series (+ series_no) ─ parent series, any depth
  ├── work (reading status) ─ work_tag
  └── copy (paper/ebook, platform, location, note)
```

- **Shared**: author and publisher names, mappings, groups and the ISBN lookup cache. **Separate for each user**: books, works, copies, series and personal overrides.
- **Groups belong to the publisher, not to the printed name.** Putting an unmapped name in a group first creates a publisher with the same name.
- **Aliases have one shared default, which each user can override.** Only administrators can change the default. Otherwise one person's mistake would affect everyone.
- **Two layers: RLS and EF query filters.** If one is missed somewhere, the other still protects the data.
- **Groups see open books, read-only.** Groups and members are set in the database, like the allowlist, and one person can be in several. An open book is visible to every group its owner is in, with everything on it: status, tags, copy notes, location and notes. The settings screen says so next to the switch.
- **The display name belongs to the user, not to Google.** Google's name is only used when the field is empty at sign-in, so a name set in the database or in the settings stays. Names with `@` are rejected, because `member_name()` hides them as email addresses.
- **Whether a book is open: the book's own setting, then series, author or publisher, then the user's default.** The default starts as not open. Series, author and publisher settings are rules, so they also cover books added later. A series without a setting takes the one above it, an author setting covers every name of the same person, in any role except 推薦人, and a publisher setting covers every name of the same publisher but not its group. If they disagree, not open wins, because opening a book by mistake is worse than hiding one. Linking works or merging series follows the same idea.
- **RLS still returns only the user's own rows.** Other people's books are read through separate `security definer` functions (`search_shared_books`, `shared_work_detail`) that check group and sharing themselves. Rejected: extending the RLS policies to open books. Every existing query, count and edit relies on seeing only its own rows, so a missed filter would mix up libraries.
- **Searching includes the group's books, browsing does not.** Own books always come first and others' are marked with the owner's name. Series and tags in the filters stay personal, so a series filter never returns someone else's books.
- **The 開放 filter uses the actual result**, after the book, rule and default settings (`my_works()` in `010`), not whether a book has its own setting. With it on, a search no longer adds the group's books, because the question is about one's own settings.
- **"No series" means no edition of the work is in a series.** `search_books` takes it as `p_direct` without a series, so its signature did not change and the previous API keeps working.
- **Title aliases belong to the work, like tags**, so all editions share them and linking keeps both sets. An alias can swap places with the title. That changes the title shown in the list and any edition with exactly the same title, and the old title becomes an alias. When adding a book the swap happens in the form, before anything is saved.
- **Author and publisher fields complete while typing, like the series field** (a native `datalist`). Rejected: a search dialog, because it takes extra taps for every name while scanning a shelf. Names from the user's own books and typed aliases are offered, with the main name shown next to an alias. The chosen name is filled in as it is and never replaced by the main name, so the form still records what is printed on the book.
- **Uploaded covers are stored in Postgres** (`book_cover`), not in object storage. The browser shrinks them to at most 900px JPEG first, usually well under 150 KB, which also removes the location and camera data in photos. A thousand covers take roughly 100 MB of the 1 GB in Neon's free plan (checked 2026-12-26), and they need no new service, key or backup. Reconsider when that becomes tight. The API accepts JPEG, PNG and WebP up to 1 MB by looking at the first bytes, and never SVG, which can contain scripts.
- **A cover belongs to one edition, and a copy can have its own** (`copy.cover_url`, `copy_cover`, `011`). A commemorative hardcover can have the same ISBN as the normal paperback, so the ISBN cannot tell them apart. A copy without its own cover shows the one of its ISBN, which is also the one looked up online. With several editions or copies the details show each one separately. `book` stays unique by ISBN, because scanning and importing rely on it.
- **A list row or grid tile has room for one cover** (`work_cover()`): the one the user picked, otherwise the oldest edition with a cover. Uploaded covers used to come first, but then a new cover on one edition replaced the picture of the whole book. The choice is stored on the book or copy, so deleting or splitting it needs no cleanup.
- **An uploaded cover is as private as its book.** The image is served by the API with the same group check, and removing it brings back the cover from the original source.
- **Series form a tree** through `series.parent_id`. A book still belongs to one series. Filtering or searching a series includes everything below it. The API prevents cycles, and the recursive queries also stop if one exists. **A main series is its own row** (`series.is_main`) that only groups and holds no books. Its name is just a name: choosing the name of a series that is being grouped does the same as typing any other name, and both can be renamed, moved or merged separately. The unique key is therefore owner, name and `is_main`. Before `006`, the chosen series itself became the main series, so renaming one renamed both and it could not be moved out. A series with books that gets something put under it gets a main series with the same name, and a main series with nothing under it is deleted. A book whose series name matches only a main series goes into a new series of that name under it (`series_for`).
- **Merging series is a real merge, unlike author and publisher aliases.** A series name is the user's own data, not something printed on the book. Main series merge with main series and ordinary series with ordinary series. The old names are kept in `series_alias`, so a later import or a new book with an old name goes to the merged series. Splitting it again means moving the books by hand.
- **Tags belong to the work**, like reading status, so all editions share them. There is no tag table: a tag exists only while a book uses it.
- **Each copy has its own note** (`copy.note`), for things true of one physical book only, such as a misprint or a signature. Tags cover all editions and `book.note` covers everything with the same ISBN, so neither can tell a misprint from a corrected copy. The copy note is searchable. An edit that leaves it out keeps the old value, because a cached older frontend does not send it.
- **Editing a book updates its copies in place** instead of recreating them, so an imported copy keeps its Readmoo ID and is still recognized on the next import.
- **Editing an alias sends only the changes, never the full member list.** The lists show only names from the user's own books and the aliases of those people and publishers, so a full list would remove names used only by others.
- **Typed aliases use the same tables as printed names.** An alias that is on no book is an `author_name` or `publisher_name` row without books, so search and personal overrides work as they are. For series it is a `series_alias` row, the same as a name left by a merge.
- **A series without books is kept, but does not block its name.** Deleting it automatically would also lose its aliases and place in the tree while books are being moved. It is listed as having no books and can be deleted. Another series can be renamed to its name and takes over its aliases.
- **A regular user can leave a shared mapping** by pointing the name at a person or publisher that stands for itself, because an override cannot be empty.
- **Reading status belongs to the work.** Finishing the paper book also counts for the ebook. Linking keeps the furthest progress, and after a split each keeps its own.
- **Editions are not merged automatically**, because similar titles do not mean the same book. Volumes marked （上） and （下） are excluded.
- **The same ISBN never creates a second book**, only another copy.

## Deployment: the frontend waits for the API

A push deploys the frontend in about 1 minute and the API in about 4. In between, the old API ignores fields it does not know, so what the user types there would be lost without an error.

- The frontend build and the API image both carry `<git hash of src>.<commit time>`, as a meta tag and as the `X-Version` header. When the app opens and the API is older, it shows a waiting screen and asks `/api/health` every 8 seconds, which does not touch the database.
- A different hash with a newer time means the frontend is the old one. It keeps working, so API changes must stay compatible with the previous frontend.
- Only checked when the app opens. A page already in use still runs the old frontend, which matches the old API, and replacing it would lose what is being typed.
- If the version cannot be read, the check is skipped. If the API deployment fails, the site stays on the waiting screen until it is fixed.
- Not chosen: deploying the frontend from GitHub Actions after the API. It needs a Cloudflare token in GitHub secrets.

## Readmoo import: a bookmarklet

No publicly available API was found. Instead, the user runs a bookmarklet on their library page while signed in. It reads the library cache in the browser and downloads JSON, which the user then uploads.

- It does not read passwords or credentials, send requests, or touch book contents.
- Books are matched by Readmoo library ID, so imports can be repeated. Status only moves forward, never back.
- Crawling or signing in on the user's behalf was ruled out, because it means storing their credentials and breaks easily.
- Risk: this is an internal Readmoo format and may stop working after a redesign. The terms of service page could not be opened at the time. **Check it for restrictions before use.**

## Kobo and Kindle import

- **Kobo's file is read in the browser, never uploaded.** Only the book list is sent. SQLite as wasm (sql.js, about 690 KB) loads only when such a file is picked and is left out of the offline cache. Rejected: reading it on the server, because it holds highlights and account data.
- **Kindle uses a bookmarklet, like Readmoo, but sends requests**: the page's own library query, on the same site, one page at a time. It handles no passwords or tokens.
- **The two Kindle sites are two platforms** (`kindle-us`, `kindle-jp`), because they are separate libraries. The same book in both gives two copies.
- **The file decides the platform**, not the chosen tab, so a wrong choice does no harm.
- **Books that were not clearly bought are not imported unless ticked**: subscriptions, loans, the user's own files, audiobooks, magazines and anything unknown. Every book can also be unticked in a list. Neither format could be checked with a real library, so the user sees what was read before anything is saved.
- **The series number is only written for new books** (`012`), so importing again never overwrites a number the user changed.

## Name

Process: Greek and Roman mythology → other mythologies → excluding Chinese mythology → checking for name clashes → Fuguruma.

A 文車 (ふぐるま, fuguruma) is a cart for carrying books. The name comes from one of the candidates, the yōkai 文車妖妃 (Fuguruma Yōhi). It was chosen because it had the fewest clashes and relates directly to books. `fuguruma` is unused on npm, PyPI and crates.io. GitHub has one ebook reader of the same name with 0 stars. **NuGet, domains and trademarks were not checked.**

| Name | Main reason against |
|---|---|
| Clio | Well-known legal software |
| Pinakes | A library system already has this name |
| Seshat | Already a book search tool and several projects; the best thematic fit and the second choice |
| Nabu | Nabu Casa (Home Assistant) |
| Proteus, Cadmus, Argus, Mimir, Munin | All names of well-known software |
| Carmenta | Package name is free, but a geographic information SDK company has the same name |
| Nisaba, Ogma, Muninn, Mneme, Sibylla, Eunomia, Polymatheia, Minerva, Mnemosyne | All have projects of the same name |

Display names considered: 文車＋ふぐるま, ふぐるま, 文ぐるま, 文くら, つんどく. The final choice was **FUGURUMA／積ん読文車**:

- Everyone can read the Latin letters, and they also show how to pronounce 文車.
- 積ん読 (tsundoku) means buying books and letting them pile up unread, with some self-deprecating humor.
- 積ん読文車 is a coined compound. 積ん読の文車 would be more natural Japanese, but sounds less like a brand.

## Visual design

Assets and scripts are in [design/](../design/README.md). Only the reasons are recorded here.

### Colors: 朱印

Library seals are traditionally stamped on books in vermilion, which makes this the best thematic fit. The neutral background does not compete with book covers.

- The five palettes of round one (青瓷, 朱漆, 藍染, 藤萌黃, 山吹墨) were removed from the app. Their colors are kept in `design/archive/palettes/`.
- Round two moved to a Japanese style: 朱印, 桜鼠, 利休, 柿渋 and 浅葱. 朱印 and 桜鼠 were picked first. In the end 朱印 became the main theme, and the other four became themes to switch to.
- Colors come from traditional Japanese colors, some adjusted for contrast. All text contrast meets WCAG AA, checked by `build_assets.py`.
- The theme and the light or dark setting are stored only on each device. By default light or dark follows the system. `theme.ts` resolves the setting to `data-scheme` on `<html>`, so the CSS has one dark selector and needs no `prefers-color-scheme` or `light-dark()`, which older iPhones lack. The home screen icon is always 朱印, because iOS does not update an icon once it is on the home screen.

### Logo: J4 half-submerged wheel (片輪車)

片輪車 is a traditional pattern in Japanese lacquerware: a cart wheel half submerged in flowing water. Here the waves are drawn as open book pages, which brings together books, a cart and a Japanese style. It has few lines and stays clear at small sizes.

Four rounds of exploration:

1. Three directions: a box cart, the book as a cart, and a wheel from the character 文
2. Eight combinations of parts for "the book as a cart", plus 8 versions in 3D. 3D was later dropped
3. Japanese motifs J1–J8. J4 was chosen, and J1, J2 and J3 were kept
4. Wordmarks T1–T4. T2 (Zen Antique) was chosen, because its stronger brush character best matches the thick lines of J4. It is converted to outlines, so no font is loaded

Everything was drawn from scratch in code, without ready-made artwork. **No trademark or similar-image search has been done, and the patterns have not been checked against historical sources.** The repo is going public **without this check having been done before the push**. It must be done before registering a trademark.
