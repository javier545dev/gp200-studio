# Round 3 — The 1975 patch/preset search

## Result

No additional downloadable patch file with readable numeric parameter values was found for a The 1975 song other than **Robbers**. Consequently, no `.tsl`, `.hlx`, or other patch file was added to `research/patches/` in this round.

The closest result remains the pre-existing official BOSS ME-80 live set. This round located an archived 2016 copy of its page, but it exposes no direct live-set file or parameter table: its download area explicitly redirects users to BOSS TONE STUDIO.

## New official evidence: archived BOSS live-set page

| Platform / classification | URL | Author | Songs covered (excluding Robbers) | File type / download path | Login | Readable values |
|---|---|---|---|---|---|---|
| BOSS TONE CENTRAL — official, Wayback copy (2016-03-13) | [archived page](https://web.archive.org/web/20160313053038id_/http://bosstonecentral.com/liveset/detail/the_1975/) | Adam Hann / BOSS | Chocolate1, Chocolate2, Pressure, Sex, Girls, Heart Out, HNSCC | No file URL exposed. Archive says to install/use BOSS TONE STUDIO; it lists ME-80 as the source device and also lists GT-100/GT-001 and ME-25 as supported categories. | No website login indicated by this page; BOSS TONE STUDIO is required. | **No numeric values.** Only effect-chain prose is readable. |

The archive page confirms that the historic public page itself did not contain a `.tsl`, `.liveset`, `.json`, ZIP, or parameter table. The Wayback CDX result set contains captures of the detail/category pages and images, but no patch-file capture. See `research/raw/community/wayback-cdx-bosstonecentral-1975.json` and `research/raw/community/wayback-boss-tone-central-the-1975-20160313.html`.

The current official URL remains: <https://bosstonecentral.com/liveset/detail/the_1975/>.

## Per-song status

`Readable` below means **numeric/device parameter values**; effect names or qualitative descriptions do not qualify.

| Song | What was found this round | Source / author | File type and access | Readable values |
|---|---|---|---|---|
| Chocolate | Official BOSS has separate Chocolate1 rhythm and Chocolate2 lead entries. Archive gives effect descriptions only. | Official BOSS / Adam Hann | App-managed BOSS live set; BOSS TONE STUDIO required; no direct file exposed. | No |
| Pressure | Official BOSS entry: compression, mild overdrive, delay. | Official BOSS / Adam Hann | Same app-managed live set. | No |
| Sex | Official BOSS entry: heavy distortion, long delay, hall reverb. | Official BOSS / Adam Hann | Same app-managed live set. | No |
| Girls | Official BOSS entry: clean, heavy compression, reverb. | Official BOSS / Adam Hann | Same app-managed live set. | No |
| Heart Out | Official BOSS entry: compressor, heavy chorus, hall reverb. | Official BOSS / Adam Hann | Same app-managed live set. | No |
| HNSCC | Official BOSS entry: overdrive, fully wet reverse delay, expression-pedal octave bend. | Official BOSS / Adam Hann | Same app-managed live set. | No |
| Love Me | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| UGH! | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| She's American | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| Somebody Else | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| The Sound | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| Settle Down | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| It's Not Living | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| Give Yourself a Try | No verified downloadable patch/preset or numeric settings located. | — | — | No |
| Me & You Together Song | No verified downloadable patch/preset or numeric settings located. | — | — | No |

## Other public-library and community checks

| Platform / query | Outcome | Parameter values / download |
|---|---|---|
| GitHub code search: `Chocolate1 ME-80`; `Adam Hann tsl` | Both exact searches returned no code hits. | No file or values. Raw JSON/stderr saved under `research/raw/community/github-code-*`. |
| GitHub code search: `1975 tsl` | Returned unrelated `TSLA` false positives, not preset files. | No file or values. |
| Line 6 CustomTone, `?q=1975` | Public page loaded, but no The 1975 CustomTone result/card or `.hlx` was present in the returned page. The page's referenced JavaScript is only a minimal CustomTone initializer; its generic Algolia script is for the Line 6 site search, not a CustomTone-patch API. | No file or values. Raw page/JS: `line6-customtone-1975.html`, `line6-customtone.44f94084.js`, `line6-algolia-search.bd33e0f3.js`. |
| TONE3000, `search?q=the 1975` | The public result page treated `1975` as gear/model text (for example Marshall/JCM captures), not the band; no The 1975 artist/song preset was identified. | No file or values. Raw page: `tone3000-search-the-1975.html`. |
| Fractal Axe-Change guessed public search URL | Returned HTTP 404. | No claim of an Axe-Change absence is made; no usable search endpoint was established. Raw response: `fractal-axechange-search-1975.html`. |
| Reddit JSON search | `reddit.com/search.json` returned HTTP 403. `old.reddit.com/search.json` returned a 200 HTML “Welcome to Reddit” page rather than JSON/search results. | No post, author, file, or values could be verified. Raw responses saved. |
| jg ME-80 user preset list | HTTPS retrieval failed certificate verification because the served certificate is expired. | Not used as evidence; no file/values. |
| Bing and DuckDuckGo discovery requests | Bing returned irrelevant generic “The” results; DuckDuckGo returned HTTP 202 interstitial responses rather than usable result pages. | No hit was inferred from either. Raw responses retained. |

## BOSS Tone Exchange technical result

The public BOSS Tone Exchange home page embeds an unauthenticated `SearchLivesets` route (`GET /searchLivesets/`) and marks individual liveset download (`GET /livesets/{{livesetId}}/download`) as authenticated. The site-side route returns the normal HTML application shell when queried directly with `keyword=1975` or `q=1975`; this round could not establish the production API-domain value required to turn that route map into a usable API call. Therefore it found no liveset IDs/titles to give the user and did not assert a false “no results” conclusion.

Raw page and bundles are retained in `research/raw/community/boss-tone-exchange-*`.

## User-actionable downloads / login

There are **no newly found direct download URLs** or authenticated liveset IDs from this round. The only exact public URL worth trying is the official BOSS live-set page:

- <https://bosstonecentral.com/liveset/detail/the_1975/> — no page login indicated; requires the matching BOSS TONE STUDIO workflow and still does not expose numeric values in the web page.

No user login is requested for a newly discovered file because none was found.

## Raw evidence

New raw captures are in `research/raw/community/`, principally:

- `wayback-cdx-bosstonecentral-1975.json`
- `wayback-boss-tone-central-the-1975-20160313.html`
- `github-code-chocolate1-me80.json`, `github-code-adam-hann-tsl.json`, `github-code-1975-tsl.json`
- `line6-customtone-1975.html`, `line6-customtone.44f94084.js`, `line6-algolia-search.bd33e0f3.js`
- `tone3000-search-the-1975.html`
- `boss-tone-exchange-home.html` and `boss-tone-exchange-*.js`
- `reddit-the-1975-tone-search.json`, `reddit-old-the-1975-tone-search.json`
- `bing-*` and `ddg-*` discovery responses
