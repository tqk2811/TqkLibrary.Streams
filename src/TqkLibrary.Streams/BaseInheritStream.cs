namespace TqkLibrary.Streams
{
    //https://devblogs.microsoft.com/pfxteam/overriding-stream-asynchrony/
    public class BaseInheritStream : Stream
    {
        protected readonly Stream _baseStream;
        readonly bool _disposeBaseStream;
#if NET5_0_OR_GREATER
        bool _disposingAsync;
#else
        const bool _disposingAsync = false;
#endif

        public BaseInheritStream(Stream baseStream, bool disposeBaseStream = true)
        {
            this._baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            this._disposeBaseStream = disposeBaseStream;
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            // Only touch the managed _baseStream when called from Dispose(), not from a finalizer.
            // During DisposeAsync the base stream is disposed asynchronously there instead.
            if (disposing && _disposeBaseStream && !_disposingAsync) _baseStream.Dispose();
        }
#if NET5_0_OR_GREATER
        public override async ValueTask DisposeAsync()
        {
            // Stream.DisposeAsync calls Dispose() synchronously; without the flag the base stream
            // would be disposed (and flushed) synchronously before its DisposeAsync ever ran.
            _disposingAsync = true;
            await base.DisposeAsync().ConfigureAwait(false);
            if (_disposeBaseStream) await _baseStream.DisposeAsync().ConfigureAwait(false);
        }
#endif
        public override bool CanRead => _baseStream.CanRead;
        public override bool CanSeek => _baseStream.CanSeek;
        public override bool CanWrite => _baseStream.CanWrite;
        public override long Length => _baseStream.Length;
        public override long Position { get => _baseStream.Position; set => _baseStream.Position = value; }
        public override bool CanTimeout => _baseStream.CanTimeout;
        public override int ReadTimeout { get => _baseStream.ReadTimeout; set => _baseStream.ReadTimeout = value; }
        public override int WriteTimeout { get => _baseStream.WriteTimeout; set => _baseStream.WriteTimeout = value; }
        public override void Flush() => _baseStream.Flush();//call from FlushAsync
        public override Task FlushAsync(CancellationToken cancellationToken) => _baseStream.FlushAsync(cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => _baseStream.Seek(offset, origin);
        public override void SetLength(long value) => _baseStream.SetLength(value);
        // Close() is intentionally not overridden: Stream.Close() calls Dispose(true), which
        // closes _baseStream only when disposeBaseStream is true.


        // APM is implemented on top of the (virtual) byte[] ReadAsync/WriteAsync instead of the
        // Stream default (which runs the synchronous Read/Write on a thread-pool thread), so it
        // stays truly asynchronous and still goes through subclass overrides of ReadAsync/WriteAsync.
        public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
            => BeginApm(ReadAsync(buffer, offset, count, CancellationToken.None), callback, state);
        public override int EndRead(IAsyncResult asyncResult)
            => EndApm<int>(asyncResult);
        public override int Read(byte[] buffer, int offset, int count)
            => _baseStream.Read(buffer, offset, count);
        // Forward the byte[] async overload directly; the Stream default would route through
        // BeginRead -> Read(byte[]) of the derived class (double-processing in subclasses that
        // intercept both Read and ReadAsync, and sync-over-async on the base stream).
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _baseStream.ReadAsync(buffer, offset, count, cancellationToken);
#if NET5_0_OR_GREATER
        // Forward Span overload directly to avoid the default array-allocating fallback.
        // Derived classes that need to intercept reads must override this overload too.
        public override int Read(Span<byte> buffer)
            => _baseStream.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _baseStream.ReadAsync(buffer, cancellationToken);
#endif




        public override IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
            => BeginApm(WriteAsyncAsBool(buffer, offset, count), callback, state);
        public override void EndWrite(IAsyncResult asyncResult)
            => EndApm<bool>(asyncResult);
        async Task<bool> WriteAsyncAsBool(byte[] buffer, int offset, int count)
        {
            await WriteAsync(buffer, offset, count, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        public override void Write(byte[] buffer, int offset, int count)
            => _baseStream.Write(buffer, offset, count);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _baseStream.WriteAsync(buffer, offset, count, cancellationToken);
#if NET5_0_OR_GREATER
        public override void Write(ReadOnlySpan<byte> buffer)
            => _baseStream.Write(buffer);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => _baseStream.WriteAsync(buffer, cancellationToken);
#endif

        static IAsyncResult BeginApm<T>(Task<T> task, AsyncCallback? callback, object? state)
        {
            var tcs = new TaskCompletionSource<T>(state);
            task.ContinueWith(t =>
            {
                if (t.IsFaulted) tcs.TrySetException(t.Exception!.InnerExceptions);
                else if (t.IsCanceled) tcs.TrySetCanceled();
                else tcs.TrySetResult(t.Result);
                callback?.Invoke(tcs.Task);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return tcs.Task;
        }
        static T EndApm<T>(IAsyncResult asyncResult)
        {
            if (asyncResult is not Task<T> task)
                throw new ArgumentException("IAsyncResult was not returned by this stream's Begin method.", nameof(asyncResult));
            return task.GetAwaiter().GetResult();
        }
    }
}
