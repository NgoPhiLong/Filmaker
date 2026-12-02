# Studio — dữ liệu sản xuất video Long Animation

Thư mục này chứa toàn bộ dữ liệu để công cụ `longanim` dựng video hoạt hình dọc 9:16 (30–90 giây):
**story.json → timeline.json → MP4** (H.264/AAC, 1080×1920, 30 fps, −14 LUFS).
Mọi bước đều xác định: cùng dữ liệu đầu vào thì ra cùng timeline và cùng video.

## Cấu trúc

```
studio/
  schemas/                 JSON Schema — hợp đồng dữ liệu (được nhúng vào longanim khi build)
  brand/brand.json         Brand bible: khung hình, safe area, màu, font, kiểu chữ, motion,
                           transition, âm thanh, nhịp thời gian, quy tắc nội dung
  brand/fonts/             Be Vietnam Pro (SIL OFL 1.1)
  brand/audio/sfx/         Thư viện SFX (tự tạo bằng tools/generate-sfx.ps1)
  characters/<id>/         character.json (+ reference/ chứa ảnh tham chiếu)
  visuals/                 Ảnh nhân vật và bối cảnh trích từ AnimationTemplate.pptx
  examples/<story-id>/     Mỗi video một thư mục: story.json, assets/, output/
```

`longanim` tìm thư viện bằng cách đi ngược lên các thư mục cha của `story.json` tới thư mục đầu tiên có
`brand/brand.json`, nên mỗi story có thể nằm ở bất kỳ đâu bên dưới `studio/`.

## Ứng dụng desktop

Cần Windows, .NET SDK 10 để build/chạy từ mã nguồn (hoặc .NET 10 Desktop Runtime khi chạy bản đã build)
và FFmpeg như với CLI. Giao diện **Windows Forms thuần**, không cần WebView2 hay trình duyệt:

```powershell
dotnet run --project src\LongAnimation.Desktop
```

Ứng dụng gọi trực tiếp pipeline C# trong cùng tiến trình, **không khởi động server**. Đóng cửa sổ khi tác vụ đang chạy
sẽ yêu cầu hủy và chờ tác vụ dừng. Dữ liệu không được tải lên mạng. Có thể chỉ định studio khác:

```powershell
dotnet run --project src\LongAnimation.Desktop -- --studio "C:\duong-dan\studio"
```

Nhấn **Hướng dẫn sử dụng** để mở hướng dẫn ngay trong ứng dụng.

1. Chọn story trong danh sách; dùng **Tải lại** nếu vừa thêm `story.json` vào studio.
2. Kiểm tra studio hoặc story, rồi chọn **Tạo prompts** và **Xem prompts** để lấy hướng dẫn vẽ ảnh, thu giọng.
3. Đặt ảnh/clip/giọng vào `assets/` theo hướng dẫn; thao tác này vẫn thực hiện bằng File Explorer.
4. Chọn **Tự ghép nhân vật và bối cảnh** nếu muốn dùng bộ thiết kế, rồi chọn **Dựng timeline** và **Render timeline**,
   hoặc **Tạo video** để chạy cả hai bước. Có thể chọn ảnh tạm khi chưa đủ hình. Thoại chưa thu vẫn không có tiếng.
5. Theo dõi nhật ký và cảnh báo; có thể yêu cầu hủy tác vụ đang chạy. Khi render thành công, chọn **Mở video**
   hoặc **Mở thư mục video**. Mỗi lần render ghi đè file MP4 đích nếu đã tồn tại.

Mục **Dựng video** cho phép chọn nhạc, đường dẫn MP4, preset, CRF và giữ thư mục làm việc. Đường dẫn tương đối
được tính từ thư mục chứa story; có thể nhập đường dẫn tuyệt đối. Chỉ chạy một tác vụ tại một thời điểm.
Giao diện điều khiển quy trình có sẵn, chưa hỗ trợ sửa story hay tải asset lên.

### Debug trong Rider

Chọn project **LongAnimation.Desktop** làm cấu hình Run/Debug rồi chạy **Debug**. Đặt breakpoint trong
`MainForm.RunActionAsync`, `StudioCommandRunner.ExecuteAsync`, `Commands`, `TimelineBuilder` hoặc `VideoRenderer`.
Pipeline chạy trong tiến trình desktop, nên có thể bước qua mã C# trực tiếp, không cần debug server riêng.

### Web UI (tùy chọn, chạy riêng)

Desktop không dùng Web UI. Nếu muốn dùng trình duyệt, chạy server độc lập:

```powershell
dotnet run --project src\LongAnimation.Web
```

Mở **http://127.0.0.1:5138** trong trình duyệt; nhấn Ctrl+C tại cửa sổ PowerShell để dừng server.
Web UI có chức năng xem/tải MP4 sau khi render.

Để mở studio khác hoặc đổi cổng khi chạy server web độc lập, truyền đường dẫn studio **tuyệt đối** và cổng sau `--`:

```powershell
dotnet run --project src\LongAnimation.Web -- --studio "C:\duong-dan\studio" --port 5139
```

Sau đó mở `http://127.0.0.1:5139`. Nếu không tìm thấy FFmpeg, xem mục **FFmpeg** bên dưới.

## Chạy longanim

Cần .NET SDK 10 và FFmpeg (`winget install Gyan.FFmpeg`).

```powershell
dotnet build Solution1.slnx
dotnet run --project src\LongAnimation.Cli -- help
# hoặc gọi trực tiếp: src\LongAnimation.Cli\bin\Debug\net10.0\longanim.exe help
```

| Lệnh | Việc làm |
|---|---|
| `validate [file\|thư-mục...]` | Kiểm tra schema + quy tắc của brand/character/story/timeline. `--no-file-check` bỏ qua kiểm tra file tham chiếu. |
| `prompts <story.json>` | Ghi `prompts.md` và `prompts.json` cạnh story: prompt vẽ ảnh từng scene, kịch bản thu giọng, tên file cần đặt. |
| `build-timeline <story.json>` | Ghép story + asset thành `timeline.json` (chưa render). |
| `render <timeline.json>` | Dựng MP4 bằng FFmpeg và tự kiểm tra kết quả. |
| `produce <story.json>` | `build-timeline` rồi `render` trong một bước. |

Tham số build: `--compose` (ghép nhân vật và nền), `--placeholders` (scene thiếu ảnh dùng thẻ storyboard tự vẽ),
`--music <file>` (nhạc nền thay cho `musicId`).
Tham số render: `--out <file.mp4>`, `--keep-work` (giữ `.work-<id>/` gồm filtergraph, `captions.ass`, `mix.wav`),
`--preset <ultrafast…veryslow>` (mặc định `medium`), `--crf <0-51>` (mặc định 18).

Mã thoát: `0` thành công · `1` có lỗi · `2` sai cú pháp · `130` bị hủy (Ctrl+C).

## Quy trình sản xuất một video

1. Tạo `studio/examples/<story-id>/story.json` (sao chép story mẫu `luong-di-dau-mat-roi`).
   `location` và `action` viết **tiếng Anh** (đi thẳng vào prompt vẽ ảnh); thoại, `onScreenText`, `caption` viết tiếng Việt.
2. `longanim validate studio` — sửa hết lỗi; đọc kỹ cảnh báo.
3. `longanim prompts studio/examples/<story-id>/story.json` — dùng `prompts.md` để vẽ ảnh và thu giọng.
4. Đặt ảnh/clip/giọng vào `assets/` theo quy ước bên dưới.
5. `longanim produce studio/examples/<story-id>/story.json` (thêm `--placeholders` khi chưa đủ ảnh, `--music <file>` nếu có nhạc).
6. Xem `output/<story-id>.mp4` trên điện thoại; xử lý các dòng `cảnh báo` trong log.

### Tự ghép nhân vật và bối cảnh

Trong ứng dụng chọn **Tự ghép nhân vật và bối cảnh**, hoặc chạy:

```powershell
dotnet run --project src\LongAnimation.Cli -- produce studio\examples\luong-di-dau-mat-roi\story.json --compose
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
| Giọng | `assets/voice/<scene>-<n>.wav\|mp3\|m4a\|aac\|ogg\|flac` | `n` = thứ tự câu thoại trong scene, bắt đầu từ 1. |
| Nhạc nền | `--music <file>` hoặc `musicId` trong `brand.audio.musicLibrary` | Tự lặp nếu ngắn hơn video; fade in/out và ducking theo brand. |

Tên file không phân biệt hoa thường. Các thư mục sau do `longanim` tự sinh và không đưa vào git:
`assets/placeholders/`, `assets/composites/`, `assets/fonts/`, `assets/sfx/`, `assets/music/`, `prompts.md`, `prompts.json`, `output/`.

### Thời lượng scene

- Scene có thoại: `leadInMs` + từng câu (độ dài file giọng; thiếu file thì ước tính theo `syllablesPerSecond` và `speed`,
  cảnh báo `BUILD_VOICE_MISSING`) + `pauseBeforeSec`/`pauseAfterSec` + `lineGapMs` giữa các câu + `tailMs`,
  tối thiểu `minSceneMs`.
- Scene không thoại: `estimatedDurationSec`, tối thiểu `minSceneMs`.
- Khi đã có giọng thật, kiểm tra lại `sfx[].atSec` (tính từ đầu scene) cho khớp nhịp thoại.

### Phụ đề

- Phụ đề lấy từ `dialogue[].text`, tự chia đoạn ≤ `maxLines` dòng × `maxCharsPerLine` ký tự, ưu tiên ngắt sau dấu câu.
- `dialogue[].caption` ghi đè chữ hiển thị khi chữ đọc khác chữ viết, ví dụ đọc “Ba trăm hai mươi nghìn.” nhưng hiện
  `"caption": "320.000 đồng."`. Không hỗ trợ xuống dòng thủ công.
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

## FFmpeg

`longanim` tìm FFmpeg theo thứ tự: biến môi trường `LONGANIMATION_FFMPEG` (file `ffmpeg.exe` hoặc thư mục chứa nó)
→ `PATH` → thư mục cài của winget. FFmpeg cần bản có libx264 và libass (bản `full_build` của Gyan có đủ).

## Kiểm thử

```powershell
dotnet test tests\LongAnimation.Tests
```

Mất khoảng 1 phút vì có render thật. Các test cần FFmpeg (probe, thẻ placeholder, render, `produce` qua `longanim.exe`)
được báo `Skipped` nếu không tìm thấy FFmpeg theo thứ tự ở trên.

## Lưu ý khi repo nằm trong OneDrive

OneDrive gắn thuộc tính ReadOnly cho thư mục đã đồng bộ; `longanim` tự xử lý khi dọn `.work-<id>/`. Render ghi nhiều file
tạm nên sẽ nhanh hơn nếu tạm dừng đồng bộ hoặc dùng `--out` trỏ ra ngoài OneDrive.

## Còn ở dạng nháp — cần duyệt trước khi sản xuất thật

- Nhân vật Long `status: draft`; bộ hình tham chiếu và cảnh ghép cần được duyệt trước khi sản xuất thật.
- Trang phục/màu của Long, font, cỡ chữ và safe area: duyệt trên điện thoại thật.
- SFX tự tổng hợp; chưa có nhạc nền có bản quyền (`light_comedy` chưa có file).
- Mức ducking hiện tại (~5 dB) đo với giọng giả; có thể cần mạnh hơn với giọng thật.
