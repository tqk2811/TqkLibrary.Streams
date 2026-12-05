# Backlog TqkLibrary.Streams

Việc còn treo / nên làm. Mục `[Cao]` xếp đầu. Xử lý xong thì xoá mục trong cùng commit với bản sửa.

### [Cao] Child stream bị dispose khi reader loop đang giao gói làm sập toàn bộ `MultiStreamHelper`

- **Vấn đề**: reader loop lấy child bằng `TryGetValue` rồi `await child.DeliverAsync(...)` (`Channel.Writer.WriteAsync`). Nếu child bị `Dispose()` (gọi `_inbound.Writer.TryComplete()`) trong lúc đó — nhất là khi channel đầy và reader loop đang chờ backpressure — `WriteAsync` ném `ChannelClosedException`, rơi vào `catch (Exception ex)` → `CompleteAllChildren(ex)` và loop kết thúc.
- **Vị trí**: `src/TqkLibrary.Streams/MultiStream/MultiStreamHelper.cs:126-139`, `:158-162`; `src/TqkLibrary.Streams/MultiStream/MultiStreamChildStream.cs:48-49`, `:128-145`.
- **Vì sao**: một consumer đóng child sớm (không đọc hết) làm hỏng mọi child khác trên cùng base stream. Nên bắt `ChannelClosedException` riêng cho từng child và bỏ gói.
- **Ngày ghi**: 2026-11-30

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
