# Backlog TqkLibrary.Streams

Việc còn treo / nên làm. Mục `[Cao]` xếp đầu. Xử lý xong thì xoá mục trong cùng commit với bản sửa.

### [Cao] `BaseInheritStream.Close()` luôn đóng base stream, bỏ qua `disposeBaseStream = false`

- **Vấn đề**: `Close()` được override thành `_baseStream.Close()`. `Stream.Dispose()` gọi `Close()`, nên mọi `using`/`Dispose()`/`DisposeAsync()` trên wrapper đều đóng base stream dù tạo với `disposeBaseStream: false`; đồng thời `base.Close()` không được gọi nên `Dispose(bool)` của wrapper (và của lớp con) không chạy qua đường `Close()`.
- **Vị trí**: `src/TqkLibrary.Streams/BaseInheritStream.cs:39` (liên quan `Dispose(bool)` dòng 14-19, `DisposeAsync` dòng 21-25).
- **Vì sao**: phá hợp đồng sở hữu `IDisposable`; người gọi giữ base stream (vd socket/NetworkStream dùng chung) bị đóng ngoài ý muốn. Áp cho mọi lớp con (`ThrottlingStream`, `ExchangeLimitStream`, `AsynchronousOnlyStream`). Chưa có test cho `disposeBaseStream = false`.
- **Ngày ghi**: 2026-11-30

### [Cao] `ExchangeLimitStream.ReadAsync(byte[], ...)` đếm byte đọc hai lần

- **Vấn đề**: `ReadAsync(byte[],int,int,CT)` gọi `base.ReadAsync(...)`; `BaseInheritStream` không override overload này nên rơi về `Stream.ReadAsync` → `BeginRead` → `Read(byte[],...)` đã override, nơi `_CalcRead`/`_UpdateRead` chạy lần nữa. Sau khi trả về, `_UpdateRead(byte_read)` lại cộng thêm lần hai.
- **Vị trí**: `src/TqkLibrary.Streams/ExchangeLimitStream.cs:27-32` (và `Read` dòng 21-26).
- **Vì sao**: quota `MaxBytesRead` cạn ở khoảng một nửa số byte thật → dữ liệu đọc bị cắt sớm. Đường này dùng thật trên netstandard2.0 (vd `CopyToAsync` gọi overload `byte[]`). Test hiện chỉ đi qua overload `Memory<byte>`.
- **Ngày ghi**: 2026-11-30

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

### [Vừa] Overload `byte[]` async của `BaseInheritStream` chạy đồng bộ (sync-over-async)

- **Vấn đề**: `BaseInheritStream` chỉ forward `ReadAsync(Memory)`/`WriteAsync(ReadOnlyMemory)` (NET5+); `ReadAsync/WriteAsync(byte[],...)`, `BeginRead/BeginWrite` không override nên đi `Stream` mặc định → gọi `Read/Write` đồng bộ của base stream trên thread pool. Trên netstandard2.0 thì mọi đường async đều như vậy.
- **Vị trí**: `src/TqkLibrary.Streams/BaseInheritStream.cs:42-73`.
- **Vì sao**: với `NetworkStream`/`SslStream` sẽ chặn thread pool thread, mất lợi ích async; cũng là nguyên nhân gốc của lỗi đếm hai lần ở `ExchangeLimitStream`.
- **Ngày ghi**: 2026-11-30

### [Thấp] `Unregister(id)` không complete inbound của child

- **Vấn đề**: `Unregister` chỉ `TryRemove` khỏi dictionary; child vẫn mở, `ReadAsync` của nó chờ mãi vì không còn ai complete channel (kể cả lúc reader loop kết thúc, `CompleteAllChildren` không thấy child này).
- **Vị trí**: `src/TqkLibrary.Streams/MultiStream/MultiStreamHelper.cs:76`.
- **Vì sao**: dễ treo consumer; nên `CompleteInbound()` khi unregister hoặc ghi rõ trong tài liệu.
- **Ngày ghi**: 2026-11-30
