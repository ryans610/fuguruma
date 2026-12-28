# Bibliographic and import sources

Researched on 2026-12-23, more NCL and publisher data on 2026-12-28. Formats, quotas and terms of external services change, so check again before starting work.

NCL is Taiwan's National Central Library (國家圖書館).

## Lookup order

`LookupService`: cache → NCL SQLite → publisher catalogue (城邦) → Google Books → Open Library. Later sources only fill in fields missing from earlier ones, and add a translator or illustrator when an earlier source has none (`AuthorText.Merge`). Raise `LookupService.Format` when lookup results change, so that older cache entries are looked up again. For books that come only from the holdings or NBINet files, Google Books provides the title and author and NCL the publisher, because library titles often lack the volume number. Nothing is cached when a book is not found or a source fails, so the next lookup tries again. The cache lasts 180 days, or one day when the author or publisher is missing, so that gaps can be filled later. Open Library is asked only when the author, publisher or cover is still missing.

| Source | State | Used for |
|---|---|---|
| NCL monthly CSV | In use | New books in Taiwan since 2024-01 |
| 城邦 catalogue | Written, tested with the real file | 城邦 and 尖端 books of any year, translators, original titles |
| Google Books | Written, parser tested with sample data | Covers, older books, foreign books |
| Open Library | Written, parser tested with sample data | Foreign books |
| Readmoo library | Works with a real account | Ebooks |
| NCL holdings and NBINet CSV files | In use | More books in Taiwan, and series suggestions |
| NBINet live lookup | Not built, **needs NCL's permission** | Older books in Taiwan |
| NDL Search | Not built | Japanese books |
| Wikidata | Not built | Suggestions for author aliases and parent companies |

## NCL "臺灣出版新書預告書訊" (upcoming books published in Taiwan)

- Dataset: <https://data.gov.tw/dataset/6730>, Open Government Data License, version 1.0. **The source must be credited on a page.** It is currently on the settings page.
- Only monthly CSV files are available. There is no query API.
- The list covers only the last 12 months. **After a gap of more than 12 months, the months in between cannot be recovered.**
- From the 2026-05 data onwards, URLs follow no pattern and must be fetched from the data.gov.tw API.
- Older URL pattern: `https://isbn.ncl.edu.tw/NEW_ISBNNet/opendata/{YYYYMM}_isbn.csv`. On the first run, use `--legacy-from 202401` to fetch these.
- The number and order of columns vary from year to year, so columns are always matched by header: `ISBN`, `申請書名` (title), `作者` (author), `出版機構` (publisher), `預訂出版日` (planned publication date). Accepted alternatives are in `HEADERS` in `build_ncl.py`.
- **There is no series field.** The author field mixes roles such as author, translator and illustrator, which `AuthorText.Parse` separates.
- Optional columns, not in every month: `建議上架分類` and `關鍵字` (漫畫, 輕小說, 小說), `分級註記` (限制級), `資料類型` (ebooks), `其他裝訂方式` (kept only for special editions such as 平裝首刷限定版). They are used for suggestions in the form. Records from a file without them keep what they had.
- About 143,000 records since 2024-01. This figure comes from another developer's notes.

GitHub's machines can reach both NCL and data.gov.tw. If that ever changes, download the files by hand and import them with `--files a.csv b.csv`.

## 城邦 catalogue

`tools/cite`, table `catalog_book` (`013`), workflow `cite-monthly.yml`.

- <https://www.cite.com.tw/download/all_catalog.xls>, linked from the home page, no sign-in, 32 MB. `robots.txt` does not cover it. The site's footer says 版權所有，禁止轉載, so **the data goes only into the private database, is only shown to signed-in users, one ISBN at a time, and must never be in git, an image, an artifact or a log**. The descriptions are not read at all.
- One sheet each for 城邦, 尖端漫畫, 尖端圖書, 格林, 商業週刊 and Smart智富, all with different headers. 21,466 ISBNs on 2026-12-28, of which about 15,350 are not in the NCL file. 5.3 MB in Postgres.
- Dates are Excel serial numbers, `20160106`, `11511` or `115.11.12` (Republic of China years).
- Several names share one cell, split by `;`, `/`, `、`, commas or a new line. A name in Latin letters on a new line after a Chinese one is the same person.
- 尖端 has no role column. Light novels are always "author / illustrator", so the second name becomes 繪. For comics the order is not reliable and both stay 著.
- Translators: 3,799 books, nearly all from the 城邦 sheet. 尖端 lists none.
- Barcodes starting with 4717 are box sets without an ISBN and are skipped.

## Translators

- **NCL monthly list**: most translated books since 2024 have one. `AuthorText.Parse` finds one in 63,424 of the 63,566 author fields that contain 譯 (2026-12-28).
- **城邦**: see above. **Readmoo**: imported with its role, but it rarely has one, see below.
- **Google Books and Open Library** do not say who did what. **NBINet and holdings files** almost never list translators.
- So comics and light novels from 角川, 東立, 青文 and 尖端 before 2024 have no source for the translator. For those the form uses the previous volume in the user's library. In the owner's 26 older translated paper books, 4 were found.

## Google Books

- Requires your own API key. Requests without a key share a global quota and are almost always blocked, so the code skips this source when no key is set.
- About 1,000 requests per day by default.
- It occasionally returns unrelated books, so the returned ISBN must be checked.
- `q=isbn:` misses some books that Google does have, and its results can lack fields. In both cases the code asks [Dynamic Links](https://developers.google.com/books/docs/dynamic-links) (`books.google.com/books?bibkeys=ISBN:…&jscmd=viewapi`, no key needed) for the volume ID, then fetches `volumes/{id}`. Example: 9789578722903, checked 2026-12-26.
- Chinese books contributed by libraries often have the publisher in pinyin ("da shi guo ji wen hua you xian gong si"). The code leaves the publisher empty then.
- The terms forbid charging users without written permission. Deal with this before ever charging for the app.

## Open Library

No key needed. Requests must include a User-Agent.

## Readmoo (讀墨)

No publicly available API was found. `web/public/readmoo-export.js` reads the library cache that the web app stores in IndexedDB.

- Library page: `https://next.readmoo.com/read#/library`
- Database `read-db`, stores used: `library_items`, `readings`, `books`, `contributors`, `publishers`, `installments`
- Relations follow JSON:API style: `library_item → reading → book → contributors/publisher`

| Readmoo | Here |
|---|---|
| `finished` | Finished (已閱讀) |
| `reading` | Reading (閱讀中) |
| Abandoned, want to read, other | Unread (尚未閱讀) |
| Borrowed books | Not imported |
| Box sets (installments) | Series |

Few books have a translator (checked in a real library of 925 books, 2026-12-28): 40 have the role `B06`, all of them were imported, and no contributor lacks a name. Of the other 885, only 6 mention 譯 in the description, in different formats, so the description is not read. The same library also uses `A38` (2 books), which is imported as 著.

The format was worked out with reference to the open source project [tarrragon/book_overview_v1](https://github.com/tarrragon/book_overview_v1), which was tested against the real site on 2026-12-16. If Readmoo changes, check that project for updates first.

A complete fake data sample is in `readmoo_store()` in `web/tests/smoke.py`.

## Kobo

`web/src/kobo.ts` reads the desktop app's `Kobo.sqlite`, or `KoboReader.sqlite` from an e-reader, in the browser with sql.js. The file is never uploaded, because it also holds highlights and account data. **Built from public documentation and tested with a made-up file only.**

- Windows path `%LOCALAPPDATA%\Kobo\Kobo Desktop Edition\Kobo.sqlite`, macOS `~/Library/Application Support/Kobo/Kobo Desktop Edition/Kobo.sqlite`.
- Table `content`, `ContentType` 6 with an empty `BookID` is a book. Columns differ between versions, so missing ones are skipped.
- `Accessibility` as in [calibre's Kobo driver](https://github.com/kovidgoyal/calibre/blob/master/src/calibre/devices/kobo/driver.py), which is written for e-readers. Whether the desktop app uses the same values is unknown.

| `Accessibility` | Meaning | Here |
|---|---|---|
| 1, 2 | Bought, also when not downloaded | Imported. Audiobooks (by `MimeType`) only when ticked |
| 8, 9 | Kobo Plus, library loan (OverDrive) | Only when ticked |
| -1 | The user's own file, or a deleted one when `IsDownloaded` is false | Only when ticked, deleted ones never |
| 4, 6 | Recommendation, preview | Never |
| Anything else | Unknown | Only when ticked |

- `ReadStatus` 0 is unread, 1 and 3 reading, 2 finished. The finished date is `LastTimeFinishedReading`, or `DateLastRead` without it.
- `Attribution` holds all authors in one text. It is split at `&`, `;`, `、` and commas, and every name gets the role 著. How Kobo writes several authors or a translator is not documented.
- A file in WAL mode cannot be opened from memory, so two header bytes are changed in the copy in memory. Changes still in `Kobo.sqlite-wal` are missing, hence the instruction to close the app first.
- Covers: `https://cdn.kobo.com/book-images/{ImageId}/353/569/90/False/cover.jpg`, checked with a public book on 2026-12-27.
- Not chosen: `kobodl` signs in by pretending to be an e-reader. It needs the user's account token, which this app should not handle.

## Kindle

`web/public/kindle-export.js` runs on `read.amazon.com` or `read.amazon.co.jp`. The two are separate libraries and are imported as separate platforms. **Built from public scripts and tested with made-up responses only.**

- `GET /kindle-library/search?query=&libraryType=BOOKS&sortType=recency&querySize=50`, then `paginationToken` until none is returned. Results are in `itemsList`. It is the query the page itself uses, not a public interface, and the scripts found are from 2021 to 2023.
- Fields: `asin`, `title`, `authors` (one text such as `甲:乙:`, usually inside an array), `productUrl` (the cover), `percentageRead`, `resourceType` (`EBOOK`, `EBOOK_SAMPLE`), `originType` (`PURCHASE`, `PRIME`, others not documented). **No ISBN, publisher, series or finished flag.**
- 95% or more counts as finished. One user reported that `percentageRead` is always 0, and the published sample items also show 0. Every book then arrives as unread. The page says so.
- Samples are never imported. Books with another origin than `PURCHASE` only when ticked.
- With an English interface titles end in "(Japanese Edition)" and the like. Only languages are removed, "(Illustrated Edition)" stays.
- The terms of Amazon and Kobo could not be opened by a script on 2026-12-27 (503 and 403). Amazon's general terms are believed to restrict robots and data extraction tools, which was not checked. **Read them before using the script.**

Both importers offer 「複製檢查資訊」, which copies column or field names and counts without titles, authors or account data. A family member can send that text when something is read wrongly. Never ask for the database file itself.

## Other ebook stores (not built)

Researched on 2026-12-24 from public documentation and open source code only. **Nothing here was tried with a real account.**

| Store | Way in | Fields | Feasibility |
|---|---|---|---|
| Google Play | Books API with the user's permission: shelf 7 "My eBooks", shelf 1 "Purchased", shelf 4 "Have Read" | Everything in a Google Books volume, usually with ISBN | Medium: documented, but whether it lists all purchases is unknown |
| 博客來 | Script on the web bookshelf. Open source downloaders use `appapi-ebook.books.com.tw`, but none of them lists the shelf | Unknown | Unknown until someone looks at a real shelf |
| BOOK☆WALKER Taiwan, HyRead, Pubu | Script on the web bookshelf | Unknown | Unknown, no working example found |
| Apple Books | `BKLibrary-*.sqlite` on a Mac, table `ZBKLIBRARYASSET` | Title, author, series, finished | Mac only |

- **Google Play**: needs an extra OAuth scope, asked for only when importing. Check whether Google then requires app verification.
- Another store needs an entry in `ImportPlatforms` (API) and `sources` (`web/src/importers.ts`), but no database change.

Sources: [Kobo schema](https://ogkevin.github.io/kobo.koplugin/dev/database/kobo/01-schema.html), [Kobo desktop paths](https://community.obsidian.md/plugins/kobo-note-sync), [kobodl](https://github.com/subdavis/kobo-book-downloader), [Kindle script](https://gist.github.com/usayamadx/9c638d9b70bc714d6dd6043fcd54085f), [Kindle Japan with sample items](https://gist.github.com/kemsakurai/9d4290497d561aeef987c2bdf2d9a3fb), [Google Books API](https://developers.google.com/books/docs/v1/using), [books-dl](https://github.com/tinidoooooooog/books-dl), [Apple Books](https://ryneandal.github.io/2026/05/07/exporting-book-metadata-from-apple-books)

## Sources not integrated yet

Bulk downloads checked on 2026-12-28 against 953 books of a real library:

| Source | Result |
|---|---|
| NCL 新書分類目錄 (PDF, from 2025-01) | Same books as the monthly list. Series for about 10%, mostly publisher labels. Not used |
| data.gov.tw, all 52,959 datasets searched, 22 downloaded | 35215 (文化部) has 63,739 other ISBNs but none of ours, 9668 (科工館) has 3. None added |
| `isbn.ncl.edu.tw` | `robots.txt` bans AI crawlers from the whole site. Only the open data files listed on data.gov.tw are used. Batch download by hand: 50 ISBNs at a time |
| 角川 | The terms forbid use without permission. **Ask first** |
| 東立, 青文 | Book pages have ISBN and translator, but no search by ISBN was found |
| 河圖, 蓋亞 | No site found, not checked |
| Open Library dump | 9.2 GB, few Chinese books |

### NCL holdings and NBINet CSV files (open data)

Checked on 2026-12-26 by downloading the files. Both use the Open Government Data License, version 1.0, like the monthly list, so `build_ncl.py` adds them to `ncl.db`.

| Dataset | File | ISBNs from Taiwan | Not in `ncl.db` yet | Series |
|---|---|---|---|---|
| [27311](https://data.gov.tw/dataset/27311), books added to the NCL catalogue | 2024 only, 118,154 rows | 45,324 | 30,178 | No |
| [7502](https://data.gov.tw/dataset/7502), NBINet union catalogue | 2026 Q3 only, 18,519 rows | 14,849 | 4,611 | Half of them |

- Together they add about 34,400 books to the 181,396 in `ncl.db`, mostly from 2022 and 2023. Coverage of older books stays patchy.
- Each dataset lists only its latest file, so they have to be collected as they appear, like the monthly list. How long each file stays is unknown.
- **All original files are stored on Google Drive first**, in `Fuguruma/ncl`, as `<kind>-<period>-<hash>.csv.gz`. The hash of the content is in the name, so nothing is uploaded twice and a corrected file never replaces the old one.
- The monthly list has priority (`rank` 0), then NBINet (1), then holdings (2). A lower source only adds missing books and fills empty fields. When the monthly list later includes a book, its data replaces theirs.
- Only books with a Taiwanese ISBN (957, 986, 626) are imported. Google Books and Open Library have better titles and author names for foreign books.
- Libraries write full company names, the monthly list short ones. Publishers are renamed to the short form by comparing books that are in both.
- Foreign authors appear here only by translated surname ("奈斯博 (Nesbø, Jo)"), which is not the name printed on the book, so they are left out.
- `集叢` is mostly a publisher's label ("Boy comic", "輕小說"), so it is only offered as a suggestion.
- `ISBN` can hold several numbers and notes: `6263000740; 9786263000742`, `9789864309924 (平裝) : NT$500`.
- 27311 has place, publisher and year in one field (`新北市 : 新文京開發出版股份有限公司, 2024.01`). 7502 has them separately, and `集叢` holds series and number (`職場競爭力Up`, `樂活 ; 8`).
- The monthly list has no files before 2024-01: 201910, 202010 and 202312 return 404.

### Older volumes of series, for 檢查重複

Checked on 2026-12-27. `ncl.db` has few books from before 2022, so 檢查重複 often cannot find the title of an older paper volume.

| Source | Result | Notes |
|---|---|---|
| Google Books, already integrated | 30 of 40 older volumes found by ISBN | Used by `/similar` when the NCL file has no record. Whether the titles include the volume number was not checked: the volume API answered 429 without a key |
| Chinese Wikipedia, MediaWiki API | 614 Taiwanese ISBNs in 18 of 20 light novel and manga articles, 491 of them not in `ncl.db` | Volume tables list the Taiwanese ISBN. Popular series only, the table format varies, CC BY-SA. Answers 429 to about 15 parallel requests |
| Open Library | 0 of the same 40 | About 104,000 books with a Taiwanese ISBN in total |
| Wayback Machine copies of the monthly list | From 2024-01 only | Nothing older than what is already in use |
| City and university libraries | See below | Nothing that adds books to Google Books |

The 40 volumes came from the Wikipedia articles, so they lean towards popular series.

### Book stores in Taiwan

Checked on 2026-12-27. No store was found to offer a public API for book data. Store pages are made for buyers, so **no scraper is built**.

| Store | Finding |
|---|---|
| 讀冊 TAAZE | ISBN search works without signing in and `robots.txt` allows it. **12 of 12 older light novel and manga volumes found, all titles with the volume number**, including the 5 that neither Google Books nor the universities have. Product pages carry JSON-LD and `books:isbn`. But its [terms](https://www.taaze.tw/static_act/member/index.htm) require written consent before using site content. **The best one to ask**: [cooperation page](https://www.taaze.tw/static_act/cooperation/index.htm) |
| 博客來 | Its [terms](https://www.books.com.tw/data/qanda/servicepolicy.htm) also require written consent. `robots.txt` blocks AI bots, so its pages were not opened |
| Readmoo 讀墨 | `robots.txt` disallows `/search/` and AI bots. No public developer program found. The library export in the user's own browser is a different matter and stays |
| 金石堂 | One paper ISBN tried: nothing found, and a title search listed only ebook editions. `/api/` is disallowed |
| BOOK☆WALKER, Pubu | `robots.txt` disallows filtered searches, or everything |
| Kobo | Affiliate product feed through Rakuten Advertising. No program for Taiwan was found |

- 誠品 answered 403 to the check. HyRead's `robots.txt` blocks AI bots, so it was not tried.
- Scraping a database is legally unsettled in Taiwan: in the Lawsnote case the founders were convicted in 2025 and [acquitted on appeal on 2026-12-03](https://www.bnext.com.tw/article/93337/lawsnote-lawbank-second-instance-acquittal), which can still be appealed.

### City and university library catalogues

Checked on 2026-12-27 with 60 older books not in `ncl.db`, taken from Chinese Wikipedia: 30 light novel and manga volumes, 30 books by Taiwanese authors. Google Books knew 55 of them. The seven universities together knew 33, **all of which Google Books also has**, so connecting them would add no books, only cleaner publisher names.

| Library | Way in | Light novels and manga | Taiwanese authors |
|---|---|---|---|
| 陽明交大 (NYCU) | Alma SRU | 7 of 30 | 23 of 30 |
| 清大 (NTHU) | Alma SRU | 0 | 19 |
| 成大 (NCKU) | Alma SRU | 0 | 16 |
| 中央 (NCU) | Alma SRU | 0 | 15 |
| 政大 (NCCU) | Alma SRU | 0 | 14 |
| 中山 (NSYSU) | Alma SRU | 1 | 14 |
| 臺大 (NTU) | Alma SRU | 0 | 8 |
| 臺師大 (NTNU) | None. WebPAC PRO, and its `robots.txt` disallows search, records and Z39.50 | | |
| 臺北市立圖書館 | None. The catalogue's `robots.txt` disallows everything, and no open data with ISBNs was found | | |
| 新北市立圖書館 | None published. The catalogue's script is obfuscated and carries a key, so its private API was not tried | | |

- SRU address: `https://<school>.alma.exlibrisgroup.com/view/sru/<institution code>?version=1.2&operation=searchRetrieve&recordSchema=marcxml&query=alma.isbn=…`, for example `ntu` with `886NTU_INST` and `nycu` with `886UST_NYCU`. It returns MARC and answered in 1 to 3 seconds for 20 ISBNs.
- Alma's SRU is [off by default and switched on by each library](https://knowledge.exlibrisgroup.com/Alma/Product_Documentation/010Alma_Online_Help_(English)/090Integrations_with_External_Systems/030Resource_Management/190SRU_SRW_Search), and needs no account here. None of the schools was found to say that others may use it, so **ask the library before using it regularly**, and never for bulk copies.
- Both city libraries release the text of their websites for reuse, but that is not an offer of an interface to the catalogue.

### NBINet live lookup (older books in Taiwan)

A union catalogue of libraries across Taiwan. It moved to Ex Libris Alma in September 2026, and SMRT was merged into it. The old Z39.50 address `nbinet3.ncl.edu.tw:210/INNOPAC` no longer works.

**Do not connect to it without NCL's permission.** NCL has [said publicly](https://catweb.ncl.edu.tw/QandA/page/32558) that it does not offer SRU, and that Z39.50 is for member libraries, [which apply for an account](https://catweb.ncl.edu.tw/QandA/page/32572). Alma's SRU address does answer without signing in, but that is not an offer to use it. Contact: the NBINet mailbox given on those pages.

Before finding those answers, 8 ISBNs were tried once over SRU: old and new, Chinese, Japanese and English. All 8 were found, with the publisher in Chinese and often translator, series and number. So it is worth asking. If allowed: one lookup per book when it is added, cached, never in bulk.

### Author aliases and publisher groups

- NCL has more than 700,000 name authority records that could suggest pen names. How to obtain them is not confirmed.
- Wikidata has alias and parent company fields, but may have little data on Taiwanese publishers.
- Build these as suggestions for an administrator to confirm. Do not apply them automatically.

### NDL Search (Japanese books)

Japan's National Diet Library provides SRU and OpenSearch. [No application is needed](https://ndlsearch.ndl.go.jp/help/api) for non-profit personal use (checked 2026-12-26). The app must say that it uses the NDL Search API, some data providers have their own terms, and parallel requests are limited.

openBD also returns Japanese books without a key, but its [terms](https://openbd.jp/terms/) allow use only for promoting or introducing books and forbid changing the data, so NDL Search fits better.
