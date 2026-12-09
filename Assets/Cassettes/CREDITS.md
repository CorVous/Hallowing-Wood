# Cassette tapes: credits

## Music (public domain recordings, via Library of Congress National Jukebox / Internet Archive; George Blood 78 transfers for the gbia items)

| Tape | Title | Performer | Year | Source |
|---|---|---|---|---|
| 01 | I'm Forever Blowing Bubbles | Selvin's Novelty Orchestra | 1919 (Victor) | archive.org/details/loc-jukebox-32883-i-m-forever-blowing-bubbles |
| 02 | I'm Forever Blowing Bubbles | Henry Burr & Albert Campbell | 1919 (Columbia) | archive.org/details/loc-jukebox-660520-i-m-forever-blowing-bubbles |
| 03 | Silver Threads Among the Gold | Elsie Baker | 1912 (Victor) | archive.org/details/loc-jukebox-131875-silver-threads-among-the-gold |
| 04 | School Days | Byron G. Harlan | 1907 (Victor) | archive.org/details/loc-jukebox-422249-school-days |
| 05 | Long, Long Ago | Elsie Baker | 1913 (Victor) | archive.org/details/loc-jukebox-133022-long-long-ago |
| 06 | In the Good Old Summer Time | Sousa's Band | 1902 | archive.org/details/loc-jukebox-4843-in-the-good-old-summer-time |
| 07 | When You and I Were Young, Maggie | George W. Johnson | 1909 (Victor) | archive.org/details/loc-jukebox-127728-when-you-and-i-were-young-maggie |
| 08 | Memories | Herbert Payne | 1920 (Zonophone) | archive.org/details/78_memories_mr-herbert-payne-van-alstyne_gbia3044169a |
| 09 | Ain't We Got Fun | Van and Schenck | 1921 (Columbia A3412) | archive.org/details/AintWeGotFun |
| 10 | The Old Oaken Bucket | Peerless Quartette | 1907 | archive.org/details/78_old-oaken-bucket_peerless-quartette_gbia0045354a |
| 11 | After the Ball | Vernon Dalhart and Company | 1925 | archive.org/details/78_after-the-ball_vernon-dalhart-and-company-chas-k-harris_gbia0527335a |
| 12 | Ben Bolt | John McCormack | 1914 | archive.org/details/78_ben-bolt_john-mccormack-thomas-dunn-english-nelson-kneass_gbia0215932a |
| 13 | Love's Old Sweet Song | Corinne Morgan | 1904 (Victor) | archive.org/details/loc-jukebox-120438-love-s-old-sweet-song |
| 14 | Three O'Clock in the Morning | Paul Whiteman Orchestra | 1922 (Victor) | archive.org/details/loc-jukebox-63256-three-o-clock-in-the-morning |
| 15 | Auld Lang Syne | Evan Williams | 1912 | archive.org/details/78_auld-lang-syne-old-scotch-melody_evan-williams-burns_gbia0171226a |
| 16 | Home, Sweet Home | Lillian Blauvelt | 1905 (Victor) | archive.org/details/loc-jukebox-121603-home-sweet-home |
| 17 | Down by the Old Mill Stream | Brunswick Quartette | 1911 (Columbia) | archive.org/details/loc-jukebox-645949-down-by-the-old-mill-stream |
| 18 | In the Shade of the Old Apple Tree | Henry Burr | 1905 (Victor) | archive.org/details/loc-jukebox-121569-in-the-shade-of-the-old-apple-tree |
| 19 | On the Banks of the Wabash | American Quartet | 1913 (Victor) | archive.org/details/loc-jukebox-132440-on-the-banks-of-the-wabash |
| 20 | Moonlight Bay Medley | Conway's Band | 1912 (Victor) | archive.org/details/loc-jukebox-131999-moonlight-bay-medley |
| 21 | When You Were Sweet Sixteen | J. W. Myers | 1901 (Victor) | archive.org/details/loc-jukebox-240668-when-you-were-sweet-sixteen |
| 22 | Sweet Genevieve | John McCormack | 1913 (Victor) | archive.org/details/loc-jukebox-132557-sweet-genevieve |
| 23 | The Love Nest | John Steel | 1920 (Victor) | archive.org/details/loc-jukebox-36794-the-love-nest |
| 24 | The Last Rose of Summer | Amelita Galli-Curci | 1921 | archive.org/details/78_the-last-rose-of-summer_amelita-galli-curci-thomas-moore_gbia0524587b |
| 25 | Let Me Call You Sweetheart | Columbia Quartette | 1911 (Columbia) | archive.org/details/loc-jukebox-646117-let-me-call-you-sweetheart |
| 26 | My Wild Irish Rose | Harry Macdonough & Haydn Quartet | 1909 (Victor) | archive.org/details/loc-jukebox-127842-my-wild-irish-rose |

Each item's mp3 was converted to `Audio/tape_NN_<slug>.ogg` with
`ffmpeg -i IN -vn -map_metadata -1 -ac 1 -ar 44100 -af loudnorm=I=-18:TP=-1.5:LRA=11 -c:a libvorbis -q:a 3 OUT.ogg`
(mono, loudness-matched). Three first-choice takes were swapped for others because their mp3s stop decoding part way (Mill Stream take 130891, Moonlight Bay take 131251 and Sweet Genevieve take 763097). Unity imports them at 22.05 kHz, Vorbis 40 %. `Tools~/tapes.csv` lists them. Credited on the credits board by the bus.

Where they are: Ain't We Got Fun only in the metal box on the pier at the green light; The Love Nest only in the
lake cabin (behind the padlock); the other 22 each in one dig box (box 1: The Last Rose of Summer) and on the shack's board.
Added 12-04: Let Me Call You Sweetheart (one copy in the TrailCaretaker_1 cabin) and My Wild Irish Rose (one in the
TrailMossHut_1 cabin), both also on the shack's board. Their items say "Public domain. Sound recording first published
1911 / 1909; statutory protection ended per Music Modernization Act, 17 U.S.C. sec. 1401" (Public Domain Mark 1.0); same
conversion, then `Tools~/tapes_loudnorm.py` on just those two (results appended to `tapes_loudnorm.txt`).

## Boombox

Poly Haven "Boombox" by Thomas Paul Mouilleron (CC0, polyhaven.com/a/boombox), via Cor's CC0 mirror: `Boombox/`,
maps cut to 1K (see `Tools~/prep_boombox.md`).

## Labels

Drawn by `Tools~/make_labels.py` (Pillow) in Caveat 600 (The Caveat Project Authors, SIL Open Font License 1.1,
`Tools~/OFL.txt`; `caveat-latin-600-normal.woff` from npm @fontsource/caveat). The font is only used to render the
label PNGs; it is not shipped as a font.

## Cassette model

The tape from Poly Haven's "Cassette Player" by Oday Abuzaeed (CC0, polyhaven.com/a/cassette_player), via Cor's CC0
mirror: `Model/` (only the tape kept, maps cut to 1K; see `Tools~/prep_cassette.md`). Our song labels are strips over its
printed writing box (`Labels/tape_strip_NN.png`); the shack board shows the same strips.
