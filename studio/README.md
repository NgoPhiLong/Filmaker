# Studio — dữ liệu sản xuất video Filmaker

Thư mục này chứa toàn bộ dữ liệu để công cụ `filmaker` dựng video hoạt hình dọc 9:16 (30–90 giây):
**story.json → timeline.json → MP4** (H.264/AAC, 1080×1920, mặc định 30 fps ở chế độ cũ, 15 fps ở chế độ nhiều lớp, −14 LUFS).
Mọi bước đều xác định: cùng dữ liệu đầu vào thì ra cùng timeline và cùng video.

## Cấu trúc

```
studio/
  schemas/                 JSON Schema — hợp đồng dữ liệu (được nhúng vào filmaker khi build)
  brand/brand.json         Brand bible: khung hình, safe area, màu, font, kiểu chữ, motion,
                           transition, âm thanh, nhịp thời gian, quy tắc nội dung
  brand/fonts/             Be Vietnam Pro (SIL OFL 1.1)
  brand/audio/sfx/         Thư viện SFX (tự tạo bằng tools/generate-sfx.ps1)
  characters/<id>/         character.json (+ reference/ chứa ảnh tham chiếu)
  visuals/                 Ảnh nhân vật và bối cảnh trích từ AnimationTemplate.pptx
  examples/<story-id>/     Mỗi video một thư mục: story.json, assets/, output/
```

`filmaker` tìm thư viện bằng cách đi ngược lên các thư mục cha của `story.json` tới thư mục đầu tiên có
`brand/brand.json`, nên mỗi story có thể nằm ở bất kỳ đâu bên dưới `studio/`.

## Ứng dụng Filmaker (Windows, WPF)

Ứng dụng Windows độc lập: không mở trình duyệt, không chạy server, không cần PowerPoint. Cần Windows,
.NET SDK 10 để build/chạy từ mã nguồn (hoặc .NET 10 Desktop Runtime khi chạy bản đã build), FFmpeg để dựng video
và Python + edge-tts để tạo giọng đọc:

```powershell
winget install Gyan.FFmpeg
python -m pip install edge-tts
dotnet run --project src\Filmaker.App
```

Ứng dụng tự tìm thư mục `studio` cạnh mã nguồn; có thể chỉ định studio khác:

```powershell
dotnet run --project src\Filmaker.App -- --studio "C:\duong-dan\studio"
```

Pipeline C# chạy ngay trong tiến trình của ứng dụng; chỉ `ffmpeg` và `edge-tts` là tiến trình con. Nhấn
**Hướng dẫn sử dụng** để mở hướng dẫn trong ứng dụng. Chỉ chạy một tác vụ tại một thời điểm; đóng cửa sổ khi tác vụ
đang chạy sẽ hủy tác vụ rồi mới đóng.

### Tab 1 — Kịch bản

Sửa trực tiếp `story.json` của kịch bản đang chọn:

- Danh sách scene: **Thêm**, **Xóa**, đổi thứ tự. Scene mới nhận mã chưa dùng (`s11`, `s12`…).
- **Cảnh và lời thoại**: mã scene, nhịp, góc máy, địa điểm và hành động (tiếng Anh, dùng cho prompt vẽ ảnh), chữ trên
  màn hình, bối cảnh, chuyển động, chuyển cảnh, nhân vật/biểu cảm/tư thế/vị trí, và bảng lời thoại (người nói, lời,
  phụ đề thay thế, cách đọc, tốc độ, khoảng nghỉ).
- **Nhân vật theo câu** và **Nền, chữ và đạo cụ**: phần trình bày của chế độ nhiều lớp (xem bên dưới).
- **Lưu kịch bản** kiểm tra dữ liệu theo schema và quy tắc studio trước khi ghi. Nếu còn lỗi, thông báo nêu vị trí lỗi
  và file không thay đổi. Nếu `story.json` đã bị sửa bên ngoài sau khi mở, ứng dụng từ chối ghi đè: chọn **Tải lại**.
- Kịch bản mới: sao chép một thư mục kịch bản có sẵn, đổi `id` trong `story.json` rồi chọn **Tải lại**.
- Scene có nhiều nhân vật, `sfx`, `brief`, `cast`, `musicId` vẫn sửa trong JSON; ứng dụng giữ nguyên các trường đó.

Tên file ảnh và giọng bám theo mã scene và số thứ tự câu. Đổi mã scene hoặc đổi thứ tự câu thì cần đổi tên file tương ứng
hoặc tạo lại giọng.

### Tab 2 — Giọng đọc (edge-tts)

- Chọn **giọng mặc định** và giọng riêng cho từng người nói (nhân vật trong `cast` hoặc `narrator`). Lựa chọn được lưu
  vào `story.voice`. Để trống thì dùng giọng theo ngôn ngữ kịch bản: tiếng Việt là `vi-VN-NamMinhNeural` cho nhân vật
  và `vi-VN-HoaiMyNeural` cho người dẫn chuyện. **Tải danh sách giọng** lấy toàn bộ giọng edge-tts hỗ trợ.
- **Tạo giọng đọc + SRT** ghi `assets/voice/<scene>-<n>.mp3` và `<scene>-<n>.srt` cho từng câu. Tốc độ đọc lấy từ
  `dialogue[].speed` (1.2 → `+20%`).
- Với edge-tts ≥ 7 chạy được bằng Python, ứng dụng ghi thêm `<scene>-<n>.words.json`: mốc thời gian từng từ do dịch
  vụ trả về, gắn với mã băm của file MP3. File này giúp phụ đề hiện đúng lúc từ được đọc và tô màu karaoke (xem
  **Phụ đề**). Không tìm được Python có module `edge_tts` thì vẫn tạo MP3 + SRT như cũ, kèm cảnh báo. Khi lấy được mốc
  từng từ, câu do máy tạo trước đây mà chưa có `.words.json` hợp lệ cũng được tạo lại.
- Chỉ câu **chưa có** hoặc **đã sửa** lời/giọng/tốc độ mới được tạo lại; `assets/voice/voice-manifest.json` ghi nhớ
  những gì đã tạo. Chọn **Tạo lại cả các câu đã tạo** để làm lại toàn bộ.
- File tự thu luôn được ưu tiên và **không bao giờ bị ghi đè**: `.wav` (hoặc định dạng ưu tiên hơn `.mp3`) cùng tên,
  và mọi `.mp3` không do ứng dụng tạo. Muốn thay bằng giọng máy thì tự xóa file đó.
- Lời thoại được gửi tới **dịch vụ giọng nói trực tuyến của Microsoft** nên cần kết nối mạng. Dịch vụ miễn phí đôi khi
  đóng kết nối; ứng dụng tự thử lại tối đa 5 lần. Câu vẫn lỗi được báo trong nhật ký: bấm tạo lại sau ít phút.

### Tab 3 — Dựng video

1. **Kiểm tra studio / kịch bản**; sửa các dòng lỗi trong nhật ký.
2. **Tạo prompts vẽ ảnh** rồi **Xem prompts**; đặt ảnh/clip vào `assets/` theo quy ước bên dưới (bằng File Explorer).
3. Chọn **Tự ghép nhân vật và bối cảnh** hoặc **Dùng ảnh tạm** nếu chưa đủ hình; chọn nhạc, file MP4, preset, CRF.
4. **Dựng timeline** rồi **Render timeline**, hoặc **Tạo video** để chạy cả hai bước. Kết quả là
   `output/<story-id>.mp4` và phụ đề `output/<story-id>.srt` khớp thời gian với video. Render ghi đè file cũ.
5. Khi xong, chọn **Mở video** hoặc **Mở thư mục video**.

Kịch bản chưa lưu sẽ được hỏi lưu trước khi chạy tác vụ, vì pipeline đọc `story.json` trên đĩa.

### Chế độ nhiều lớp

Bật **Chế độ nhiều lớp** trong tab Kịch bản và chọn FPS (mặc định 15). Chế độ này thay thế cách xử lý hình của
`--compose`/`--placeholders`; tắt nó để giữ cách dựng cũ. Mỗi scene hỗ trợ tối đa một nhân vật Long:

1. **Nền** (tab *Nền, chữ và đạo cụ*): màu đơn giản, bối cảnh trong studio hoặc ảnh/clip được phép dùng. **Tự chọn**
   ưu tiên file nền đã chọn, rồi `assets/clips/<scene>`, `assets/images/<scene>`, cuối cùng là bối cảnh studio.
   Ảnh/clip ngang được thu vừa khung dọc, không cắt thẳng khung ngang; phần dư phía trên/dưới là bản mờ của chính
   hình đó (`brand.video.containFill: "blur"`, mặc định) hoặc màu nền (`"color"`). Tránh nền đã có Long nếu
   không muốn nhân vật bị lặp.
2. **Nhân vật theo câu**: để trống để kế thừa thiết lập scene hoặc chọn tư thế, biểu cảm, vị trí và ẩn/hiện. Mốc trống
   tự bám thời lượng từng file giọng; mốc nhập tay tính bằng **mili giây từ đầu scene**. Không tạo chuyển động khẩu hình.
3. **Chữ và đạo cụ**: thêm lớp chữ hoặc ảnh; chọn câu hoặc thời điểm bắt đầu/kết thúc, và hộp X/Y/rộng/cao theo tỉ lệ
   0–1 của khung 9:16. Với chữ, hộp xác định tâm đặt chữ, không cắt chữ theo hộp. Màn kết thúc dùng trường chữ của
   scene cuối; cần tự kiểm tra bố cục sau khi render.
4. Ảnh Long hiện trong suốt cả ở một số vùng bên trong mặt. **Khung trắng sau nhân vật** là giải pháp tạm, không sửa
   alpha ảnh gốc; có thể tắt nếu không cần. Cảnh cận mặt ưu tiên biểu cảm; ảnh toàn thân dùng biểu cảm có sẵn.
5. **Chuyển động vào/ra** (cột *Vào* và *Ra* ở cả hai bảng; JSON: `animateIn`/`animateOut` của `beats[]` và
   `elements[]`): mờ dần (`fade`), trượt sang trái/phải/lên/xuống (`slide_left`… — tên là hướng chuyển động, ví dụ
   `slide_left` vào từ bên phải và ra về bên trái), phóng to (`pop`, chỉ khi vào) và di chuyển (`move`, chỉ cho nhân
   vật: trượt từ vị trí của câu trước). Để trống là xuất hiện/biến mất ngay. Thời lượng lấy từ
   `brand.timing.layerAnimationMs` (mặc định 350 ms; `0` tắt toàn bộ). Khi dựng timeline, preset được đổi thành
   keyframe `animation: { x, y, scale, opacity }` trên lớp (x/y là độ lệch theo tỉ lệ khung, `atMs` tính từ đầu lớp,
   có `easing`); có thể sửa tay trong `timeline.json` rồi render lại.

   ```json
   "beats": [{ "line": 2, "position": "left", "animateIn": "move", "animateOut": "slide_left" }],
   "elements": [{ "text": "Ý chính", "line": 2, "x": 0.1, "y": 0.1, "width": 0.8, "height": 0.1, "animateIn": "slide_up", "animateOut": "fade" }]
   ```
6. **Lưu kịch bản**, rồi dựng lại timeline. File ảnh/clip mới được sao chép vào `assets/layered/` khi lưu.

### Debug trong Rider

Mở `Filmaker.slnx`, chọn project **Filmaker.App** làm cấu hình Run/Debug rồi chạy **Debug**. Điểm đặt breakpoint hữu ích:
`MainWindow.RunActionAsync`, `ScriptDocument.Save`, `VoiceGenerator.GenerateAsync`, `EdgeTtsClient.SynthesizeAsync`,
`StudioCommandRunner.ExecuteAsync`, `TimelineBuilder`, `VideoRenderer`.

## Cấu trúc mã nguồn

| Project | Vai trò |
|---|---|
| `Filmaker.Core` | Model, schema, quy tắc kiểm tra, dựng timeline. `Scripts/` là module kịch bản: `ScriptDocument` (đọc/sửa/kiểm tra/lưu `story.json`), `VoiceScript` (trích câu thoại và giọng), `SrtWriter`. |
| `Filmaker.Media` | FFmpeg: đo media, ghép hình, phụ đề ASS, render, loudness. |
| `Filmaker.Speech` | Wrapper edge-tts: `EdgeTtsCommand` (tìm edge-tts), `EdgeTtsClient` (tạo MP3 + SRT, danh sách giọng), `VoiceGenerator` (tạo giọng cho cả kịch bản). |
| `Filmaker.Cli` | Dòng lệnh `filmaker`. |
| `Filmaker.App` | Ứng dụng WPF. |
| `Filmaker.Tests` | Kiểm thử tự động (`dotnet test Filmaker.slnx`). |

## Chạy filmaker

Cần .NET SDK 10, FFmpeg (`winget install Gyan.FFmpeg`) và, cho lệnh `voice`, Python + `python -m pip install edge-tts`.

```powershell
dotnet build Filmaker.slnx
dotnet run --project src\Filmaker.Cli -- help
# hoặc gọi trực tiếp: src\Filmaker.Cli\bin\Debug\net10.0\filmaker.exe help
```

| Lệnh | Việc làm |
|---|---|
| `validate [file\|thư-mục...]` | Kiểm tra schema + quy tắc của brand/character/story/timeline. `--no-file-check` bỏ qua kiểm tra file tham chiếu. |
| `prompts <story.json>` | Ghi `prompts.md` và `prompts.json` cạnh story: prompt vẽ ảnh từng scene, kịch bản thu giọng, tên file cần đặt. |
| `voice <story.json>` | Tạo `assets/voice/<scene>-<n>.mp3` và `.srt` cho từng câu thoại bằng edge-tts. `--overwrite` tạo lại cả câu đã tạo. File tự thu không bị ghi đè. |
| `build-timeline <story.json>` | Ghép story + asset thành `timeline.json` (chưa render). |
| `render <timeline.json>` | Dựng MP4 bằng FFmpeg, tự kiểm tra kết quả và ghi phụ đề `.srt` cạnh MP4. |
| `produce <story.json>` | `build-timeline` rồi `render` trong một bước. |

Tham số build: `--compose` (ghép nhân vật và nền), `--placeholders` (scene thiếu ảnh dùng thẻ storyboard tự vẽ),
`--music <file>` (nhạc nền thay cho `musicId`).
Tham số render: `--out <file.mp4>`, `--keep-work` (giữ `.work-<id>/` gồm filtergraph, `captions.ass`, `mix.wav`),
`--preset <ultrafast…veryslow>` (mặc định `medium`), `--crf <0-51>` (mặc định 18).

Mã thoát: `0` thành công · `1` có lỗi · `2` sai cú pháp · `130` bị hủy (Ctrl+C).

## Quy trình sản xuất một video

1. Tạo `studio/examples/<story-id>/story.json` (sao chép story mẫu `luong-di-dau-mat-roi`).
   `location` và `action` viết **tiếng Anh** (đi thẳng vào prompt vẽ ảnh); thoại, `onScreenText`, `caption` viết tiếng Việt.
2. `filmaker validate studio` — sửa hết lỗi; đọc kỹ cảnh báo.
3. `filmaker prompts studio/examples/<story-id>/story.json` — dùng `prompts.md` để vẽ ảnh (và thu giọng nếu tự thu).
4. Đặt ảnh/clip vào `assets/` theo quy ước bên dưới; `filmaker voice studio/examples/<story-id>/story.json` để tạo
   giọng đọc cho các câu chưa có giọng.
5. `filmaker produce studio/examples/<story-id>/story.json` (thêm `--placeholders` khi chưa đủ ảnh, `--music <file>` nếu có nhạc).
6. Xem `output/<story-id>.mp4` trên điện thoại; xử lý các dòng `cảnh báo` trong log. Phụ đề rời nằm ở
   `output/<story-id>.srt` (phụ đề cũng đã được in sẵn vào hình).

### Tự ghép nhân vật và bối cảnh

Trong ứng dụng chọn **Tự ghép nhân vật và bối cảnh**, hoặc chạy:

```powershell
dotnet run --project src\Filmaker.Cli -- produce studio\examples\luong-di-dau-mat-roi\story.json --compose
```

Ảnh hoặc clip có sẵn của scene vẫn được ưu tiên. Với scene chưa có hình, công cụ chọn ảnh Long theo `camera`,
`characters[].pose`, `expression` và `position`, rồi ghép với nền. Cảnh cận mặt ưu tiên biểu cảm; cảnh khác ưu tiên
tư thế toàn thân. Ảnh tư thế có biểu cảm cố định, không ghép được tùy ý hai thành phần. Trường `action` không tự tạo
đạo cụ hay tương tác; cảnh được ghép bằng ảnh tĩnh và motion khung hình, chưa có hoạt ảnh nhân vật hay lip-sync.
Hãy xem ảnh và cảnh báo trước khi dùng; các tư thế/biểu cảm thiếu được báo rõ.

Chọn nền bằng `backgroundId` trong từng scene: `bedroom`, `workspace`, `living_room`, `kitchen`, `cafe`, `street`
hoặc `plain`. Nếu không khai báo, hệ thống thử suy ra từ `location` và cảnh báo để người dùng kiểm tra; không nhận
diện được sẽ báo lỗi. Mỗi ảnh ghép được ghi lại vào `assets/composites/`, và được tạo lại khi dựng timeline.
Không dùng `--placeholders` để che lỗi ghép cảnh: sửa thông tin hoặc cung cấp ảnh/clip riêng.

## Quy ước asset (cạnh story.json)

| Loại | Đường dẫn | Ghi chú |
|---|---|---|
| Clip video | `assets/clips/<scene>.mp4\|mov\|webm\|mkv` | Được ưu tiên hơn ảnh; phát nguyên bản (không áp motion). Clip ngắn hơn scene thì giữ khung cuối. |
| Ảnh | `assets/images/<scene>.png\|jpg\|jpeg\|webp` | Nên đúng 1080×1920. Sai tỉ lệ sẽ bị cắt; ảnh nhỏ bị phóng to (có cảnh báo). |
| Giọng | `assets/voice/<scene>-<n>.wav\|mp3\|m4a\|aac\|ogg\|flac` | `n` = thứ tự câu thoại trong scene, bắt đầu từ 1. Nhiều định dạng cùng tên thì lấy theo thứ tự này, nên `.wav` tự thu thắng `.mp3` do edge-tts tạo. `<scene>-<n>.words.json` (do `voice` tạo) chỉ được dùng khi khớp đúng file giọng được chọn. |
| Nhạc nền | `--music <file>` hoặc `musicId` trong `brand.audio.musicLibrary` | Tự lặp nếu ngắn hơn video; fade in/out và ducking theo brand. |

Tên file không phân biệt hoa thường. Các thư mục sau do `filmaker` tự sinh và không đưa vào git:
`assets/placeholders/`, `assets/composites/`, `assets/layered-generated/`, `assets/fonts/`, `assets/sfx/`,
`assets/music/`, `prompts.md`, `prompts.json`, `output/`. File người dùng trong `assets/layered/` không bị bỏ qua.

### Thời lượng scene

- Scene có thoại: `leadInMs` + từng câu (độ dài file giọng; thiếu file thì ước tính theo `syllablesPerSecond` và `speed`,
  cảnh báo `BUILD_VOICE_MISSING`) + `pauseBeforeSec`/`pauseAfterSec` + `lineGapMs` giữa các câu + `tailMs`,
  tối thiểu `minSceneMs`.
- Scene không thoại: `estimatedDurationSec`, tối thiểu `minSceneMs`.
- Khi đã có giọng thật, kiểm tra lại `sfx[].atSec` (tính từ đầu scene) cho khớp nhịp thoại.

### Phụ đề

- Phụ đề lấy từ `dialogue[].text`, tự chia đoạn ≤ `maxLines` dòng × `maxCharsPerLine` ký tự, ưu tiên ngắt sau dấu câu.
- Có `.words.json` khớp file giọng: mỗi đoạn hiện đúng lúc từ đầu tiên của nó được đọc (tối thiểu ~500 ms/đoạn).
  Không có thì thời lượng câu được chia theo số ký tự như trước.
- `dialogue[].caption` ghi đè chữ hiển thị khi chữ đọc khác chữ viết, ví dụ đọc “Ba trăm hai mươi nghìn.” nhưng hiện
  `"caption": "320.000 đồng."`. Khi đó chỉ mốc từ đầu/cuối được dùng để bỏ khoảng lặng. Không hỗ trợ xuống dòng thủ công.
- **Karaoke** (mặc định tắt): thêm `"highlightColor": "#FFD23F"` vào một kiểu trong `brand.captionStyles`. Từng từ
  chuyển sang màu đó khi được đọc (ASS `\kf`). Chỉ áp dụng cho đoạn có mốc từng từ; đoạn khác hiện như thường.
- `onScreenText` hiện ở đầu khung với kiểu `title` (chữ hoa).

## Âm thanh

- **Trộn**: giọng (`voiceGainDb`), SFX (`sfxGainDb` + `gainDb` từng cue), nhạc (`musicGainDb`, fade in/out,
  tự giảm nhạc khi có giọng nếu `duckMusicUnderVoice`).
- **Chuẩn hóa loudness**: đo EBU R128 rồi áp **một mức gain cố định** tới `targetLufs` (−14 LUFS, chuẩn TikTok/Reels/Shorts),
  không nén động. Limiter chỉ bật khi gain đẩy đỉnh vượt `truePeakDb` (−1.5 dBTP) và giảm đỉnh tối đa 6 dB.
- File MP4 được **đo lại** sau khi xuất và in ra: `Âm lượng: … LUFS, gain … dB → … LUFS, true peak … dBTP`.
  Lệch mục tiêu quá ±1 LU hoặc vượt true peak sẽ có cảnh báo. Video nhỏ hơn mục tiêu thường do SFX/nhạc có đỉnh cao
  so với giọng: giảm `gainDb` của SFX hoặc thu giọng to và đều hơn.

## Mở rộng thư viện

- Tạo lại 4 SFX mặc định (whoosh, pop, ding, sad_trombone — tổng hợp bằng FFmpeg, dùng tự do):
  `powershell -ExecutionPolicy Bypass -File tools/generate-sfx.ps1`
- Thêm SFX/nhạc: chép file vào `brand/audio/...`, khai báo trong `brand.audio.sfxLibrary` / `musicLibrary` với `file` và
  `license`. Mục chưa có `file` vẫn dùng được trong story nhưng bị bỏ qua khi dựng (có cảnh báo).
- Thêm nhân vật: `characters/<id>/character.json` (id trùng tên thư mục), khai báo biểu cảm/tư thế, thêm ảnh tham chiếu
  vào `reference/`, duyệt xong thì đổi `status` thành `approved`.

## Tiến hóa schema

Mọi file JSON có `schemaVersion` (hiện là `1` cho brand, character, story, timeline). Khi đọc, file cũ hơn được nâng
cấp qua chuỗi migration trong `src/Filmaker.Core/Json/Migrations/` trước khi kiểm tra schema; file mới hơn bản
`filmaker` đang chạy bị từ chối (`SCHEMA_VERSION_NEWER`) thay vì đọc sai. Ứng dụng luôn ghi lại phiên bản hiện tại.

Quy tắc khi sửa schema:

- Ưu tiên **thêm trường optional** với hành vi mặc định như cũ: không cần nâng phiên bản.
- Chỉ khi buộc phải đổi tên, đổi kiểu hoặc đổi ý nghĩa một trường: nâng `schemaVersion` của loại file đó (schema
  `maximum` và `CurrentVersions`), thêm một `IDocumentMigration` từ bản cũ sang bản mới, kèm test migrate file cũ.

## FFmpeg

`filmaker` tìm FFmpeg theo thứ tự: biến môi trường `FILMAKER_FFMPEG` (file `ffmpeg.exe` hoặc thư mục chứa nó)
→ `PATH` → thư mục cài của winget. FFmpeg cần bản có libx264 và libass (bản `full_build` của Gyan có đủ).

## Kiểm thử

```powershell
dotnet test tests\Filmaker.Tests
```

Mất khoảng 1 phút vì có render thật. Các test cần FFmpeg (probe, thẻ placeholder, render, `produce` qua `filmaker.exe`)
được báo `Skipped` nếu không tìm thấy FFmpeg theo thứ tự ở trên.

## Lưu ý khi repo nằm trong OneDrive

OneDrive gắn thuộc tính ReadOnly cho thư mục đã đồng bộ; `filmaker` tự xử lý khi dọn `.work-<id>/`. Render ghi nhiều file
tạm nên sẽ nhanh hơn nếu tạm dừng đồng bộ hoặc dùng `--out` trỏ ra ngoài OneDrive.

## Còn ở dạng nháp — cần duyệt trước khi sản xuất thật

- Nhân vật Long `status: draft`; bộ hình tham chiếu và cảnh ghép cần được duyệt trước khi sản xuất thật.
- Trang phục/màu của Long, font, cỡ chữ và safe area: duyệt trên điện thoại thật.
- SFX tự tổng hợp; chưa có nhạc nền có bản quyền (`light_comedy` chưa có file).
- Mức ducking hiện tại (~5 dB) đo với giọng giả; có thể cần mạnh hơn với giọng thật.
