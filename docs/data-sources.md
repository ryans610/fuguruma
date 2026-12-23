# Bibliographic and import sources

Researched on 2026-12-23. Formats, quotas and terms of external services change, so check again before starting work.

NCL is Taiwan's National Central Library (國家圖書館).

## Lookup order

`LookupService`: cache → NCL SQLite → Google Books → Open Library. Later sources only fill in fields missing from earlier ones. Nothing is cached when a book is not found or a source fails, so the next lookup tries again. The cache lasts 180 days.

| Source | State | Used for |
|---|---|---|
| NCL monthly CSV | Written, **never run on a real file** | New books in Taiwan since 2024-01 |
| Google Books | Written, parser tested with sample data | Covers, older books, foreign books |
| Open Library | Written, parser tested with sample data | Foreign books |
| Readmoo library | Written, **never tested with a real account** | Ebooks |
| NBINet | Not built | Older books in Taiwan |
| NCL SMRT, Wikidata | Not built | Suggestions for author aliases and parent companies |
| NDL Search | Not built | Japanese books |

## NCL "臺灣出版新書預告書訊" (upcoming books published in Taiwan)

- Dataset: <https://data.gov.tw/dataset/6730>, Open Government Data License, version 1.0. **The source must be credited on a page.** It is currently on the settings page.
- Only monthly CSV files are available. There is no query API.
- The list covers only the last 12 months. **After a gap of more than 12 months, the months in between cannot be recovered.**
- From the 2026-05 data onwards, URLs follow no pattern and must be fetched from the data.gov.tw API.
- Older URL pattern: `https://isbn.ncl.edu.tw/NEW_ISBNNet/opendata/{YYYYMM}_isbn.csv`. On the first run, use `--legacy-from 202401` to fetch these.
- The number and order of columns vary from year to year, so columns are always matched by header: `ISBN`, `申請書名` (title), `作者` (author), `出版機構` (publisher), `預訂出版日` (planned publication date). Accepted alternatives are in `HEADERS` in `build_ncl.py`.
- **There is no series field.** The author field mixes roles such as author, translator and illustrator, which `AuthorText.Parse` separates.
- About 143,000 records since 2024-01. This figure comes from another developer's notes.

Still unknown: whether GitHub's machines can reach the NCL and data.gov.tw. If they cannot, download the files by hand and import them with `--files a.csv b.csv`.

## Google Books

- Requires your own API key. Requests without a key share a global quota and are almost always blocked, so the code skips this source when no key is set.
- About 1,000 requests per day by default.
- It occasionally returns unrelated books, so the returned ISBN must be checked.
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

The format was worked out with reference to the open source project [tarrragon/book_overview_v1](https://github.com/tarrragon/book_overview_v1), which was tested against the real site on 2026-12-16. If Readmoo changes, check that project for updates first.

A complete fake data sample is in `readmoo_store()` in `web/tests/smoke.py`.

## Sources not integrated yet

### NBINet (older books in Taiwan)

A union catalogue of libraries across Taiwan with more than 14 million records, accessed over Z39.50. **Do not import it in bulk.** Cache each book as it is looked up.

Not confirmed yet: connection parameters, whether registration is needed, and whether Azure can connect. Test with the ISBNs of 20 older books first. If it does not work, stay with Google Books.

The .NET packages are old: Zoom.Net lists only Windows. Options are `DigitalPlatform.Z3950`, or installing YAZ in the image and calling it through P/Invoke. The current image is chiseled and has no package manager, so installing YAZ means changing the base image or copying it from another stage.

### Author aliases and publisher groups

- NCL SMRT has more than 700,000 name authority records that could suggest pen names. How to obtain them is not confirmed.
- Wikidata has alias and parent company fields, but may have little data on Taiwanese publishers.
- Build these as suggestions for an administrator to confirm. Do not apply them automatically.

### NDL Search (Japanese books)

Japan's National Diet Library provides SRU and OpenSearch. Check first whether registration is required.
