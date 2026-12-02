namespace LongAnimation.Desktop;

internal static class UsageGuide
{
    public const string Text = """
        LONG ANIMATION STUDIO — HƯỚNG DẪN SỬ DỤNG

        Đây là ứng dụng Windows Forms thuần, không mở trình duyệt, không chạy server web.
        Cần FFmpeg để ghép hình và render. Dữ liệu được lưu trên máy.

        1. CHỌN STUDIO VÀ STORY
        • Studio phải có brand\brand.json, characters\ và các thư mục story.
        • Chọn story trong danh sách. Chọn Tải lại sau khi thêm hoặc sửa story.json.
        • Mở thư mục story để sửa dữ liệu hoặc chép asset bằng File Explorer.

        2. KIỂM TRA VÀ CHUẨN BỊ
        • Kiểm tra studio hoặc Kiểm tra story; sửa các dòng “lỗi” trong nhật ký.
        • Bỏ qua kiểm tra file tham chiếu chỉ dùng khi kiểm tra dữ liệu nháp.
        • Tạo prompts rồi Xem prompts để xem hướng dẫn vẽ ảnh và kịch bản thu giọng.
        • Ảnh: assets\images\<scene-id>.png (hoặc jpg, jpeg, webp).
        • Clip: assets\clips\<scene-id>.mp4 (hoặc mov, webm, mkv).
        • Giọng: assets\voice\<scene-id>-<số-câu>.wav (hoặc mp3, m4a…).
        • Thiếu giọng: thời lượng được ước tính, nhưng video không có tiếng thoại ở đó.

        3. DÙNG BỘ THIẾT KẾ NHÂN VẬT VÀ BỐI CẢNH
        • Chọn Tự ghép nhân vật và bối cảnh để dùng bộ hình trong studio\visuals.
        • Ảnh hoặc clip scene có sẵn luôn được ưu tiên.
        • Cảnh cận mặt ưu tiên biểu cảm; các cảnh khác ưu tiên tư thế toàn thân.
        • Nền trong story dùng backgroundId: bedroom, workspace, living_room, kitchen, cafe, street hoặc plain.
        • Thiếu backgroundId: thử suy ra từ location; xem cảnh báo và kiểm tra lại.
        • Ảnh ghép ghi vào assets\composites. Đây là hình tĩnh với chuyển động khung hình.
        • Chưa có rig/lip-sync; action, đạo cụ và tương tác với bối cảnh không được tự tạo.
        • Dùng ảnh tạm chỉ để xem trước khi thiếu ảnh/clip. Nó không che lỗi ghép cảnh.

        4. DỰNG VIDEO
        • Dựng timeline: tạo timeline.json nhưng chưa xuất MP4.
        • Render timeline: dựng video từ timeline.json đã có.
        • Tạo video: chạy cả hai bước trong một lần.
        • Nhạc và MP4 có thể chọn bằng nút Chọn… hoặc nhập đường dẫn.
        • Đường dẫn tương đối được tính từ thư mục story.
        • MP4 mặc định: output\<story-id>.mp4. Render sẽ ghi đè nếu file đã tồn tại.
        • Preset ultrafast thích hợp để xem thử; medium là mặc định.
        • CRF mặc định 18; số thấp hơn cho hình nét hơn và file thường lớn hơn.
        • Giữ thư mục làm việc khi cần kiểm tra filtergraph, phụ đề và âm thanh.

        5. THEO DÕI VÀ XEM KẾT QUẢ
        • Nhật ký hiển thị tiến trình, lỗi và cảnh báo.
        • Chỉ chạy một tác vụ tại một thời điểm. Hủy tác vụ để dừng.
        • Thành công: chọn Mở video hoặc Mở thư mục video.
        • Đóng ứng dụng khi đang chạy sẽ yêu cầu hủy và chờ tác vụ dừng.

        6. DEBUG TRONG RIDER
        • Chọn project LongAnimation.Desktop làm cấu hình Run/Debug.
        • Đặt breakpoint trong MainForm.RunActionAsync, StudioCommandRunner.ExecuteAsync,
          Commands, TimelineBuilder hoặc VideoRenderer; chạy Debug.
        • Pipeline C# chạy trực tiếp trong tiến trình desktop, không qua HTTP hay tiến trình CLI riêng.

        FFmpeg: cài bằng winget install Gyan.FFmpeg, hoặc đặt LONGANIMATION_FFMPEG
        trỏ tới ffmpeg.exe hay thư mục chứa ffmpeg và ffprobe.
        """;
}
