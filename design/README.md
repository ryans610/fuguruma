# Design assets

The reasons behind these choices are in [docs/decisions.md](../docs/decisions.md#visual-design).

## In use

Each folder is one theme: `shuin` 朱印 (main), `sakuranezu` 桜鼠, `rikyu` 利休, `kakishibu` 柿渋, `asagi` 浅葱.

| File | Use |
|---|---|
| `J4-half-wheel-logo.svg` | Official logo: a half-submerged wheel (片輪車) whose waves are open book pages |
| `J3-library-seal.svg` | Library seal "文車", used as the sign-off on the settings page |
| `J1-shoguruma-crest.svg` | Book cart crest, spare asset |
| `J2-sakura-books.svg` | Cherry blossom and books crest, spare asset |
| `wordmark*.svg` | Title FUGURUMA／積ん読文車, left-aligned and centered, for light and dark backgrounds |

## 朱印 palette

| Name | Color | Use |
|---|---|---|
| 墨 (ink) | `#1F1E1D` | Text, buttons, icon background |
| 朱 (vermilion) | `#D9421C` | Library seal, subtitle |
| 朱, light | `#F0562C` | Logo wheel, vermilion on dark backgrounds |
| 朱, dark | `#B5330F` | Small text and links on light backgrounds, for sufficient contrast |
| 白練 (off-white) | `#F3F3F1` | Page background, logo pages |
| 銀鼠 (silver gray) | `#AFAFB0` | Secondary |

The full palettes of all five themes are in `scripts/themes.py`.

## Editing and regenerating

```
pip install playwright fonttools brotli && playwright install chromium
python design/scripts/build_assets.py
```

Run this after editing `themes.py`. It updates `web/src/palettes.css`, the SVG files here and the app icons. If contrast falls below WCAG AA, it stops without writing any files.

A new theme must also be registered in `web/src/theme.ts`.

| Script | Contents |
|---|---|
| `themes.py` | The five theme palettes |
| `build_assets.py` | Generates the official assets. `--wordmark` also rebuilds the title and needs `FONT_DIR` set first, see `title.py` |
| `logo_wa.py` | Drawing code for J1–J8 |
| `title.py` | Converts text to outlines |
| `logo_round1.py`, `logo_round2_2d.py` | Drawing code for the flat motifs of the first two rounds |
| `logo_round2_3d_blender.py` | Blender script for the 3D versions (`pip install bpy`) |

`AppLogo.vue`, `LibrarySeal.vue` and `Wordmark.vue` in `web/src/components/` are not updated automatically. If a shape changes (not just its color), paste in the new path by hand.

## Exploration records in `archive/`

Not adopted, kept for reference.

| Folder | Contents |
|---|---|
| `logo-round1/` | Box cart `box`, the book as a cart `book`, wheel from the character 文 `wen`, five colors each |
| `logo-round2-2d/` | Eight combinations of book and wheel, 2A–2H |
| `logo-round2-3d/` | Blender renders at 1024 px: 3A, 3B, 3C, 3D and 3F correspond to 2A, 2B, 2C, 2D and 2F; 3L black lacquer with gold, 3P glossy toy, 3W wood |
| `logo-round3-wa/` | Japanese style: J5 stitched binding (和綴じ本), J6 ensō circle (円相), J7 court carriage (御所車), J8 wheel in a circle (丸に車), in 朱印 and 桜鼠 |
| `palettes/round1.json` | The five palettes of round one: 青瓷, 朱漆, 藍染, 藤萌黃, 山吹墨 |
| `boards/` | Comparison boards from that time. `app-current.png` shows the current app |

`boards/palettes-round1.png` was redrawn from the palette values. It is not the original image.

## License and origins

- **This folder is not covered by the repo's MIT license. All rights reserved.** See [README.md](../README.md#license) for the full scope.
- The wordmark is [Zen Antique](https://fonts.google.com/specimen/Zen+Antique) (SIL Open Font License 1.1) converted to outlines.
- All motifs were drawn from scratch in code, with ideas taken from traditional Japanese patterns. **No trademark or similar-image search has been done, and the patterns have not been checked against historical sources.**
