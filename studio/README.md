# Studio — dữ liệu sản xuất video Long Animation

Thư mục này chứa toàn bộ dữ liệu để công cụ `longanim` dựng video hoạt hình dọc 9:16 (30–90 giây):
**story.json → timeline.json → MP4** (H.264/AAC, 1080×1920, mặc định 30 fps ở chế độ cũ, 15 fps ở chế độ nhiều lớp, −14 LUFS).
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

## Add-in PowerPoint

Add-in chạy trực tiếp trong PowerPoint trên Windows, không cần web server hoặc FFmpeg. Cần PowerPoint **64-bit**,
.NET 10 SDK và .NET 10 Windows Desktop Runtime **64-bit**. Để cài từ mã nguồn, đóng mọi cửa sổ PowerPoint, mở
PowerShell tại thư mục chứa `Solution1.slnx` và chạy:

```powershell
.\tools\install-powerpoint-addin.ps1
```

Sau đó mở PowerPoint và chọn tab **Long Animation → Chỉnh cảnh và xuất video**. Script chỉ đăng ký add-in cho
người dùng Windows hiện tại, không yêu cầu quyền quản trị và không tự đóng PowerPoint. Nếu không tìm thấy PowerPoint,
có thể truyền `-PowerPointExePath "C:\duong-dan\POWERPNT.EXE"`. Chạy lại script khi cập nhật mã; nó từ chối
ghi đè đăng ký khác hoặc cài trong khi PowerPoint đang chạy.

### Tạo cảnh và xuất MP4

1. Mỗi slide là một cảnh. Tạo bố cục dọc trong **Thiết kế → Kích thước Slide → Tùy chỉnh**, đặt tỉ lệ rộng:cao
   **9:16**, rồi tự sắp xếp nền, các tư thế Long, chữ và đạo cụ. Thứ tự trước/sau được chỉnh trong PowerPoint.
   Có thể dùng nhóm để các thành phần của một tư thế hiện/ẩn cùng lúc.
2. Chọn slide trong PowerPoint, mở add-in và chọn **Nạp slide đang chọn**. Nhập thời lượng tối thiểu, mỗi câu thoại
   trên một hàng và chọn file giọng nếu có. Bật phụ đề tự động nếu muốn, rồi chọn **Lưu cấu hình slide**.
   Độ dài file giọng được PowerPoint đọc khi xuất; câu chưa có giọng được ước tính thời gian nhưng **không có tiếng**.
3. Chọn một hình, chữ hoặc cả nhóm trên slide. Trong tab **Hình và mốc thời gian**, chọn **Nạp hình đang chọn**,
   đặt vai trò và mốc hiện/ẩn rồi **Lưu mốc cho hình**. Mỗi mốc dùng số câu bắt đầu từ 1 **hoặc** mili giây tính
   từ đầu slide; số câu 0/ô ms trống là đầu hoặc cuối slide. Mốc kết thúc theo câu nghĩa là ẩn ngay trước câu đó.
   Ví dụ, đặt tư thế đầu **kết thúc trước câu 2** và tư thế kế **bắt đầu từ câu 2** để đổi tư thế theo thoại.
   Vai trò chỉ giúp phân loại, không tự vẽ hay đổi tư thế. Hình có mốc sẽ hiện trong khoảng đó kể cả khi đang ẩn
   trong Selection Pane; hình không có mốc giữ trạng thái hiển thị của slide.
4. Lặp lại cho các cảnh rồi lưu bài trình chiếu bằng **Ctrl+S**: cấu hình của add-in được lưu trong slide và hình,
   không tự ghi file PowerPoint. Nếu chuyển bài trình chiếu, mang theo các file giọng: đường dẫn được lưu tương đối
   với bài đã lưu, hoặc tuyệt đối nếu chọn giọng trước khi lưu bài.
5. Chọn **Xuất MP4**. Mặc định là 1080×1920 và 15 fps; các lựa chọn độ phân giải/FPS khác có trong cửa sổ.
   PowerPoint có thể làm tròn kích thước, FPS và thời lượng thực tế; lựa chọn thử nhanh khoảng 270×480 có thể ra
   268×480. Mức âm lượng giữ theo file gốc, không chuẩn hóa tự động. Kiểm tra video và các cảnh báo sau khi xuất.

Mỗi trạng thái hiển thị phải dài ít nhất một khung hình, ví dụ tối thiểu 67 ms ở 15 fps. Nếu khoảng thời gian quá
ngắn, hãy tăng thời lượng thoại/khoảng nghỉ hoặc chỉnh lại mốc bắt đầu và kết thúc của đối tượng.

Thời lượng cảnh ít nhất bằng giá trị đã nhập và có thể dài hơn để đủ thoại. Mỗi slide tối đa 60 câu,
bài trình chiếu tối đa 60 slide và 120 trạng thái hình. Không tạo khẩu hình. Slide ngang được thu vừa vào khung dọc
với viền, **không tự bố trí lại**; muốn video dọc hợp lý, hãy tự thiết kế slide 9:16.

Add-in xuất các trạng thái tĩnh theo mốc của Long Animation. **Animation và chuyển cảnh gốc của PowerPoint bị bỏ qua
và được cảnh báo**; âm thanh/video nhúng, clip nền, đối tượng OLE và nội dung liên kết không được hỗ trợ và bị từ chối.
Muốn dùng clip nền hiện tại phải dùng pipeline desktop/CLI bên dưới. Chỉ sử dụng hình, âm thanh hoặc video có quyền dùng.

Nút **Hủy xuất** không dừng ngay bộ mã hóa của PowerPoint: nếu PowerPoint đang dựng, add-in chờ file tạm hoàn tất
rồi bỏ kết quả, không ghi đè file đích. Giữ PowerPoint mở cho đến khi hủy xong. Nếu PowerPoint bị đóng đột ngột,
dữ liệu tạm có thể còn trong thư mục `%TEMP%\LongAnimation-PowerPoint-...`.

Nếu không thấy tab **Long Animation**, hãy đóng PowerPoint và chạy lại lệnh cài đặt. Sau đó kiểm tra
**File → Options → Add-ins → Manage: COM Add-ins** hoặc **Disabled Items**; nếu add-in bị chính sách cơ quan vô
hiệu hóa, hãy liên hệ bộ phận IT.

### Gỡ cài đặt và debug

Đóng PowerPoint rồi chạy:

```powershell
.\tools\uninstall-powerpoint-addin.ps1
```

Script chỉ gỡ đăng ký của add-in hiện tại; các bản đã publish được giữ lại tại
`%LOCALAPPDATA%\LongAnimation\PowerPointAddIn\releases` để tránh xóa nhầm dữ liệu. Có thể tự xóa các thư mục này sau
khi gỡ cài đặt nếu không cần nữa.

Để debug trong Rider, cài bản có symbol bằng `.\tools\install-powerpoint-addin.ps1 -Configuration Debug`, mở PowerPoint,
rồi **Attach to Process** vào `POWERPNT.EXE` bằng debugger .NET. Đặt breakpoint tại `PowerPointAddIn.OpenEditor`,
`PowerPointEditor.ExportAsync`, `PowerPointExporter.ExportAsync` hoặc `PowerPointNativePresentation.PrepareSlide`.
Không có server riêng cần debug.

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
4. Chọn **Chỉnh timeline nhiều lớp** nếu muốn bố trí nền, nhân vật và chữ/đạo cụ theo thời gian. Hoặc chọn
   **Tự ghép nhân vật và bối cảnh** để dùng cách ghép hình tĩnh cũ. Sau đó chọn **Dựng timeline** và **Render timeline**,
   hoặc **Tạo video** để chạy cả hai bước. Có thể chọn ảnh tạm khi chưa đủ hình. Thoại chưa thu vẫn không có tiếng.
5. Theo dõi nhật ký và cảnh báo; có thể yêu cầu hủy tác vụ đang chạy. Khi render thành công, chọn **Mở video**
   hoặc **Mở thư mục video**. Mỗi lần render ghi đè file MP4 đích nếu đã tồn tại.

Mục **Dựng video** cho phép chọn nhạc, đường dẫn MP4, preset, CRF và giữ thư mục làm việc. Đường dẫn tương đối
được tính từ thư mục chứa story; có thể nhập đường dẫn tuyệt đối. Chỉ chạy một tác vụ tại một thời điểm.
Giao diện cho phép sửa phần trình bày của story và sao chép ảnh/clip được chọn vào story; các phần nội dung khác vẫn sửa trong JSON.

### Timeline nhiều lớp

Trong **Chỉnh timeline nhiều lớp**, bật chế độ và chọn FPS (mặc định 15). Chế độ này thay thế cách xử lý hình của
`--compose`/`--placeholders`; tắt nó để giữ cách dựng cũ. Mỗi scene hỗ trợ tối đa một nhân vật Long:

1. Chọn nền màu, bối cảnh trong studio hoặc ảnh/clip được phép dùng. **Tự chọn** ưu tiên file nền đã chọn, rồi
   `assets/clips/<scene>`, `assets/images/<scene>`, cuối cùng là bối cảnh studio. Ảnh/clip ngang được thu vừa khung dọc,
   phần dư là màu nền, không cắt thẳng khung ngang. Tránh nền đã có Long nếu không muốn nhân vật bị lặp.
2. Với từng câu thoại, để trống để kế thừa thiết lập scene hoặc chọn tư thế, biểu cảm, vị trí và ẩn/hiện. Mốc trống
   tự bám thời lượng từng file giọng; mốc nhập tay tính bằng **mili giây từ đầu scene**. Thiếu giọng thì chỉ ước tính
   thời lượng, không sinh giọng nói. Không tạo chuyển động khẩu hình.
3. Thêm lớp chữ hoặc ảnh đạo cụ; chọn câu hoặc thời điểm bắt đầu/kết thúc, và hộp X/Y/rộng/cao theo tỉ lệ 0–1 của
   khung 9:16. Với chữ, hộp xác định tâm đặt chữ, không giới hạn kích thước hay cắt chữ theo hộp. Có thể chỉnh
   tiêu đề/màn kết thúc bằng trường chữ của scene cuối; cần tự kiểm tra bố cục sau khi render.
4. Ảnh Long hiện trong suốt cả ở một số vùng bên trong mặt. **Khung trắng sau Long** là giải pháp tạm, không sửa alpha
   ảnh gốc; có thể tắt nếu không cần. Cảnh cận mặt ưu tiên biểu cảm; ảnh toàn thân dùng biểu cảm có sẵn.
5. **Lưu và đóng**, rồi **Dựng timeline** hoặc **Tạo video**. File ảnh/clip mới được sao chép vào `assets/layered/`
   khi lưu; hủy không sao chép. Nếu story đã thay đổi bên ngoài, editor từ chối ghi đè. Timeline cũ không tự cập nhật.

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
