# Large and many files: video, batch, server (#70)

Issue: #70 (Phase 4 spike). Probe: `--largefilesprobe` ([Probes/README.md](../../Probes/README.md)).
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#large-files), *Large files*.
Machine: i5-13420H, 8 cores, SSD, 16 GB, ffmpeg as installed by FF.

**Question.** Can the way FF writes and sends large and many files be made faster without losing picture quality?

**Answer: yes, in two places, with the same pixels.** Video frames can go straight into ffmpeg instead of through PNG files: 1.4 to 3.6 times
faster from finished frames and no temporary files (#2429). Files from a render server can go straight to disk: about 5 times faster, and files
over about 805 MB arrive at all (#2430). The review also found failures that lose finished work (#2427, #2428). Saving a normal still picture is
already fast.

## 1. What FF does today

| route | how | verdict |
|---|---|---|
| Still picture, poster (PNG, TIFF) | strips compressed on all cores | good; limits in §5 |
| Scene video, slideshow, ffmpeg video | each frame a PNG file through Skia, four at a time; then ffmpeg reads them all | slow (§2), loses errors (§4) |
| Zoom video in batch, Windows' MP4 writer | MP4 directly, and a PNG file for every frame; batch keeps them unless told not to | by design in batch |
| Zoom video on the server | the same, but the client never gets the PNG files | wasted work, in #2429 |
| Cluster video | ffmpeg fed through a pipe with the workers' PNG files | good |
| Live recording | PNG files, errors kept and reported | good, the model for §4 |
| Server to client | 1 MB pieces as base64 text; the client collects them in memory | slow, limited (§3) |
| Cluster worker to master | raw bytes behind the message | good, the model for §3 |

## 2. Video frames

From finished frames in memory to a finished video. The two ways give the same pixels in every decoded frame (checksum of each frame).

| | today | of it PNG files | pipe | faster |
|---|---|---|---|---|
| 1080p, 60 frames, high quality H.264 | 5.6 s | 2.9 s | 2.7 s | 2.1x |
| 1080p, FFV1 | 4.0 s | 2.7 s | 1.1 s | 3.6x |
| 1080p, lossless H.264 | 8.3 s | 2.7 s | 5.4 s | 1.5x |
| 4K, 16 frames, high quality H.264 | 5.8 s | 2.5 s | 3.2 s | 1.9x |
| 4K, FFV1 | 3.9 s | 2.4 s | 1.3 s | 2.9x |
| 4K, lossless H.264 | 7.5 s | 2.4 s | 5.4 s | 1.4x |

- These numbers leave out rendering. A video whose frames take seconds each gains little. One that renders fast is held to about 6 frames a
  second at 4K, and 22 at 1080p, by the PNG files alone.
- The files take 1.4 MB a frame at 1080p and 5 MB at 4K: 9 GB for a minute of 4K at 30 frames a second.
- Skia's PNG encoder takes 580 ms of one core for a 4K frame. FF's own `ParallelPngWriter` takes 50 to 60 ms on all cores, and its file is smaller.
  Where PNG files are still wanted (`--keep-frames`, GIF), it should write them.
- The price of the pipe: when ffmpeg fails in the middle there are no PNG files to encode again. #2429 has to settle that.

## 3. From server to client

A file sent by the shipped server to the shipped client over TLS on one machine; both share the process, so the memory is of both. Memory is
the range of two runs.

| file | today | memory | direct | memory |
|---|---|---|---|---|
| 100 MB | 4 s | 580 to 1650 MB | 0.4 s | 50 to 70 MB |
| 400 MB | 7.2 s | 3.0 to 3.1 GB | 1.3 s | 200 to 240 MB |
| 820 MB | **fails** after 10.9 s | 1.4 to 2.4 GB | 2.6 s | 560 to 690 MB |

The client turns the finished file into one base64 text, and a .NET text holds about 1 billion characters, which is about 805 MB of file.
Lossless 4K video has 5.4 MB a frame, so the limit is reached after about 150 frames, 5 seconds.

*Direct* is a prototype. It sends the same pieces with the same checksums, but as raw bytes behind each message (FF's cluster does that already
for tiles), and writes each to disk as it comes. Its memory still grows, because it takes a new buffer for each piece. The server's request limits
(16 billion pixels a video) allow far larger files than 805 MB.

## 4. Lost frames

If one frame cannot be written, the error is dropped. ffmpeg stops at the gap and reports success. In the probe frame 10 of 30 fails: the
video has 9 frames, nobody is told, and the temporary frames are deleted. A full disk does the same in a long export. #2427.

## 5. Very large pictures

| save | what happens | limit |
|---|---|---|
| JPEG, a side over 65,500 pixels | the app ends at once; the error comes from native code and cannot be caught | libjpeg-turbo |
| WebP, a side over 16,383 pixels | PNG content under the `.webp` name, no message | WebP format |
| any, with watermark, over 2 GiB of pixels | the save fails after the render | Skia |
| TIFF over 4 GiB | refused with a message | TIFF 6.0 |

2 GiB is about 536 megapixels; 48 x 36 inches at 600 DPI is 622. All of these appear only after the render is done. #2428 asks before it starts.
Posters that do not fit in memory at all are #191.

## 6. Decision

| part | decision |
|---|---|
| Raw frames into ffmpeg | **Go.** Slice 1, #2429, after #2427 |
| Files straight from server to disk | **Go.** Slice 2, #2430 |
| Lost frames; size limits | Bugs #2427 and #2428, next debt batch |
| Another codec or lower quality for speed | **No.** The codec settings stay as they are |
| Faster PNG for stills | **No.** 50 to 60 ms for 4K is enough |

Not measured: the server's double writing (its cost is one PNG file a frame, 50 to 60 ms at 4K), a real network, a slow or full disk, Linux, and a
cluster (batch 3R).

## 7. Predictions made before measuring

| prediction | result |
|---|---|
| Skia PNG over 600 ms a 4K frame, `ParallelPngWriter` at least 5 times less | 580 ms; 10 times less |
| pipe gives the same frames, twice as fast for high quality at 1080p, less for lossless | yes: 2.1 times, and 1.4 to 1.5 for lossless H.264. FFV1 gains most (2.9 to 3.6) |
| a lost frame shortens the video without a word | yes |
| client memory 4 to 6 times the file, failure at about 805 MB | 6 to 16 times; failure confirmed at 820 MB |
| lossless 4K passes 805 MB within 10 seconds of video | after about 5 |
| watermark fails over 2 GiB, wide WebP becomes PNG | yes to both; the JPEG crash was not expected |
| the server's double writing costs a quarter of the time outside rendering | not measured |
