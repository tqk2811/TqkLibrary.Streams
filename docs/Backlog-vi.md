# Backlog TqkLibrary.Streams

Việc còn treo / nên làm. Mục `[Cao]` xếp đầu. Xử lý xong thì xoá mục trong cùng commit với bản sửa.

### [Vừa] `CreateChildStream` với id trùng gửi FIN cho child đang sống

- **Vấn đề**: khi `TryAdd` thất bại, code gọi `child.Dispose()` trên child mới; `Dispose` gửi FIN (body rỗng) cho cùng `id` qua base stream.
- **Vị trí**: `src/TqkLibrary.Streams/MultiStream/MultiStreamHelper.cs:63-66`; `MultiStreamChildStream.cs:141`.
- **Vì sao**: phía remote nhận FIN cho id đang dùng và kết thúc đọc child hợp lệ. Nên huỷ child tạm mà không gửi FIN.
- **Ngày ghi**: 2026-11-30

### [Vừa] `BeginRead/BeginWrite` của `BaseInheritStream` chạy đồng bộ (sync-over-async)

- **Vấn đề**: `ReadAsync/WriteAsync(byte[],...)` đã forward thẳng base stream (2026-12-06), nhưng `BeginRead/BeginWrite` vẫn không override nên đi `Stream` mặc định → gọi `Read/Write` đồng bộ của base stream trên thread pool.
- **Vị trí**: `src/TqkLibrary.Streams/BaseInheritStream.cs` (khối comment `BeginRead`/`BeginWrite`).
- **Vì sao**: với `NetworkStream`/`SslStream` sẽ chặn thread pool thread khi người gọi dùng APM. Lưu ý forward thẳng sẽ bỏ qua `Read` override của lớp con (vd `ExchangeLimitStream` không đếm quota) nên lớp con cần override tương ứng.
- **Ngày ghi**: 2026-11-30

### [Thấp] `Unregister(id)` không complete inbound của child

- **Vấn đề**: `Unregister` chỉ `TryRemove` khỏi dictionary; child vẫn mở, `ReadAsync` của nó chờ mãi vì không còn ai complete channel (kể cả lúc reader loop kết thúc, `CompleteAllChildren` không thấy child này).
- **Vị trí**: `src/TqkLibrary.Streams/MultiStream/MultiStreamHelper.cs:76`.
- **Vì sao**: dễ treo consumer; nên `CompleteInbound()` khi unregister hoặc ghi rõ trong tài liệu.
- **Ngày ghi**: 2026-11-30
