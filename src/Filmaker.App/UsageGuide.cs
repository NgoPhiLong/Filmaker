namespace Filmaker.App;

internal static class UsageGuide
{
    public const string Text = """
        FILMAKER — HƯỚNG DẪN SỬ DỤNG

        Ứng dụng Windows độc lập (WPF): không mở trình duyệt, không chạy server.
        Cần FFmpeg để ghép hình và render; cần Python + edge-tts để tạo giọng đọc.

        1. CHỌN STUDIO VÀ KỊCH BẢN
        • Studio là thư mục có brand\brand.json, characters\ và các thư mục chứa story.json.
        • Chọn kịch bản trong danh sách ở đầu cửa sổ. Tải lại sau khi sửa file bên ngoài.
        • Kịch bản mới: sao chép một thư mục kịch bản có sẵn, đổi "id" trong story.json rồi Tải lại.

        2. TAB KỊCH BẢN
        • Danh sách bên trái là các scene: Thêm, Xóa, đổi thứ tự bằng ▲ ▼.
        • Cảnh và lời thoại: mã scene, nhịp, góc máy, địa điểm, hành động, nhân vật và bảng lời thoại.
          Mỗi dòng là một câu: người nói, lời thoại, phụ đề thay thế (nếu khác lời), tốc độ, khoảng nghỉ.
        • Nhân vật theo câu: đổi tư thế, biểu cảm, vị trí, hiện/ẩn theo từng câu (chế độ nhiều lớp).
        • Nền, chữ và đạo cụ: nền màu, bối cảnh studio hoặc ảnh/clip; thêm chữ và ảnh đạo cụ
          với vị trí X/Y/rộng/cao theo tỉ lệ 0–1 của khung dọc 9:16.
        • Cột Vào / Ra (cả nhân vật và chữ/đạo cụ): mờ dần, trượt sang trái/phải/lên/xuống, phóng to (chỉ khi vào)
          hoặc di chuyển (nhân vật: trượt từ vị trí của câu trước). Để trống là hiện/ẩn ngay.
          Thời lượng theo brand.timing.layerAnimationMs (mặc định 350 ms, 0 để tắt).
        • Ảnh/clip ngang được thu vừa khung dọc; phần dư là bản mờ của chính hình đó
          (tắt bằng "containFill": "color" trong brand.video).
        • Bật Chế độ nhiều lớp để dựng nền, nhân vật và chữ/đạo cụ thành các lớp riêng (mặc định 15 fps,
          không có chuyển động khẩu hình).
        • Lưu kịch bản: dữ liệu được kiểm tra theo schema và quy tắc studio trước khi ghi. Nếu còn lỗi,
          thông báo sẽ nêu vị trí lỗi và file không bị thay đổi. File đã bị sửa bên ngoài sẽ không bị ghi đè.
        • Đổi mã scene hoặc thứ tự câu làm tên file ảnh/giọng không còn khớp: kiểm tra lại assets.

        3. TAB GIỌNG ĐỌC (edge-tts)
        • Cài một lần: python -m pip install edge-tts
          (hoặc đặt biến môi trường FILMAKER_EDGE_TTS trỏ tới edge-tts.exe).
        • Lời thoại được gửi tới dịch vụ giọng nói trực tuyến của Microsoft, nên cần kết nối mạng.
        • Chọn giọng mặc định và giọng riêng cho từng người nói; Tải danh sách giọng để xem mọi giọng.
          Để trống: tiếng Việt dùng NamMinh cho nhân vật và HoaiMy cho người dẫn chuyện.
        • Tạo giọng đọc + SRT: mỗi câu tạo assets\voice\<scene>-<số-câu>.mp3 và .srt.
          Chỉ câu chưa có hoặc đã sửa lời/giọng/tốc độ mới được tạo lại.
        • Với edge-tts ≥ 7 (python -m pip install -U edge-tts), mỗi câu có thêm .words.json: mốc thời gian từng từ
          để phụ đề hiện đúng lúc đọc. Muốn tô màu từng từ (karaoke), thêm "highlightColor" vào kiểu phụ đề
          trong brand.json.
        • File tự thu (wav, mp3… do bạn đặt vào) được ưu tiên và không bao giờ bị ghi đè.
        • Dịch vụ miễn phí đôi khi từ chối kết nối; ứng dụng tự thử lại. Câu vẫn lỗi: bấm tạo lại sau ít phút.

        4. TAB DỰNG VIDEO
        • Kiểm tra studio / kịch bản: xem lỗi và cảnh báo trong Nhật ký.
        • Tạo prompts vẽ ảnh: ghi prompts.md để vẽ ảnh từng scene.
          Ảnh: assets\images\<scene>.png (hoặc jpg, jpeg, webp). Clip: assets\clips\<scene>.mp4.
        • Tự ghép nhân vật và bối cảnh: dùng bộ hình trong studio cho scene chưa có ảnh/clip.
        • Dùng ảnh tạm: thẻ storyboard cho scene chưa có ảnh, chỉ để xem trước.
        • Dựng timeline: tạo timeline.json. Render timeline: xuất MP4 từ timeline đã có.
        • Tạo video: làm cả hai bước. Kết quả là output\<mã-kịch-bản>.mp4 và file phụ đề .srt cùng tên,
          khớp thời gian với video. Render ghi đè file cũ.
        • Preset ultrafast để xem thử; CRF càng nhỏ càng nét (mặc định 18).

        5. NHẬT KÝ VÀ KẾT QUẢ
        • Chỉ chạy một tác vụ tại một thời điểm; Hủy tác vụ để dừng.
        • Thành công: chọn Mở video hoặc Mở thư mục video.
        • Đóng ứng dụng khi đang chạy sẽ hủy tác vụ rồi mới đóng.

        6. DEBUG TRONG RIDER
        • Mở Filmaker.slnx, chọn project Filmaker.App làm cấu hình Run/Debug.
        • Điểm đặt breakpoint hữu ích: MainWindow.RunActionAsync, ScriptDocument.Save,
          VoiceGenerator.GenerateAsync, EdgeTtsClient.SynthesizeAsync, TimelineBuilder, VideoRenderer.
        • Toàn bộ pipeline chạy trong tiến trình của ứng dụng; chỉ ffmpeg và edge-tts là tiến trình con.

        FFmpeg: winget install Gyan.FFmpeg, hoặc đặt FILMAKER_FFMPEG trỏ tới ffmpeg.exe hay thư mục chứa nó.
        Dòng lệnh: filmaker validate | prompts | voice | build-timeline | render | produce (xem filmaker help).
        """;
}
