# Backlog TqkLibrary.Streams

Việc còn treo / nên làm. Mục `[Cao]` xếp đầu. Xử lý xong thì xoá mục trong cùng commit với bản sửa.

### [Thấp] `MultiStreamHelper.Dispose` huỷ `_writeLock` khi còn lượt ghi đang giữ lock

- **Vấn đề**: `Dispose`/`DisposeAsync` gọi `_writeLock.Dispose()` mà không chờ các `SendChunkAsync` đang chạy (kể cả FIN fire-and-forget của child); lượt ghi đó gọi `Release()` trên semaphore đã huỷ → `ObjectDisposedException` thay vì lỗi rõ ràng, và `WaitAsync` đang chờ có thể không bao giờ được đánh thức.
- **Vị trí**: `src/TqkLibrary.Streams/MultiStream/MultiStreamHelper.cs` (`SendChunkAsync`, `Dispose`, `DisposeAsync`).
- **Vì sao**: cần chọn cách tắt (huỷ CTS cho writer, đếm lượt ghi đang chạy, hay không huỷ semaphore) — quyết định thiết kế nhỏ, chưa sửa.
- **Ngày ghi**: 2026-12-06
