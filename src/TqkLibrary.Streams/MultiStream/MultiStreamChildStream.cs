#if NET5_0_OR_GREATER
using System.Threading.Channels;

namespace TqkLibrary.Streams
{
    /// <summary>
    /// A single logical stream multiplexed inside a <see cref="MultiStreamHelper{TId}"/>. Reads
    /// surface bytes received from the matching child on the peer; writes are chunked into packets
    /// and serialized onto the shared base stream.
    /// Async-only: the synchronous Read/Write overrides throw <see cref="NotSupportedException"/>.
    /// </summary>
    public sealed class MultiStreamChildStream<TId> : Stream where TId : unmanaged
    {
        readonly TId _id;
        readonly Func<TId, ReadOnlyMemory<byte>, CancellationToken, ValueTask> _sendAsync;
        readonly Action<MultiStreamChildStream<TId>> _onDispose;
        readonly int _maxBodySize;
        readonly Channel<byte[]> _inbound;
        byte[]? _currentChunk;
        int _currentOffset;
        int _disposed;

        internal MultiStreamChildStream(
            TId id,
            Func<TId, ReadOnlyMemory<byte>, CancellationToken, ValueTask> sendAsync,
            Action<MultiStreamChildStream<TId>> onDispose,
            int packageBodyMaxSize,
            int perChildBufferCapacity)
        {
            _id = id;
            _sendAsync = sendAsync;
            _onDispose = onDispose;
            _maxBodySize = packageBodyMaxSize;
            int channelCapacity = Math.Max(1, perChildBufferCapacity / Math.Max(1, packageBodyMaxSize));
            _inbound = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(channelCapacity)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait,
            });
        }

        /// <summary>The id this child is registered under in its <see cref="MultiStreamHelper{TId}"/>.</summary>
        public TId Id => _id;

        // Called by the reader loop to push a packet body to this child. Awaits if the bounded
        // channel is full (backpressure - stalls the reader loop, which stalls all children).
        // If the inbound channel was completed (child disposed locally, or remote FIN already
        // received) the packet is dropped so one closed child cannot stop the shared reader loop.
        internal async ValueTask DeliverAsync(byte[] body, CancellationToken cancellationToken)
        {
            try
            {
                await _inbound.Writer.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                // drop packet for this child only
            }
        }

        // Called on remote FIN, baseStream EOF, or fatal reader-loop error.
        internal void CompleteInbound(Exception? error = null)
            => _inbound.Writer.TryComplete(error);

        // Marks the child disposed without sending FIN or notifying the helper. Used for a child
        // that was never registered (duplicate id), whose FIN would hit the live child.
        internal void Abandon()
        {
            Interlocked.Exchange(ref _disposed, 1);
            _inbound.Writer.TryComplete();
        }

        public override bool CanRead => true;
        public override bool CanWrite => Volatile.Read(ref _disposed) == 0;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

#pragma warning disable CS0809 // sync overrides intentionally disabled on this async-only stream
        [Obsolete]
        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("Use ReadAsync");
        [Obsolete]
        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException("Use WriteAsync");
        [Obsolete]
        public override int Read(Span<byte> buffer)
            => throw new NotSupportedException("Use ReadAsync");
        [Obsolete]
        public override void Write(ReadOnlySpan<byte> buffer)
            => throw new NotSupportedException("Use WriteAsync");
#pragma warning restore CS0809

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0) return 0;
            while (true)
            {
                if (_currentChunk is null || _currentOffset >= _currentChunk.Length)
                {
                    _currentChunk = null;
                    _currentOffset = 0;
                    bool more;
                    try
                    {
                        more = await _inbound.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (ChannelClosedException)
                    {
                        return 0;
                    }
                    if (!more) return 0;
                    if (!_inbound.Reader.TryRead(out _currentChunk)) continue;
                }

                int toCopy = Math.Min(_currentChunk.Length - _currentOffset, buffer.Length);
                _currentChunk.AsSpan(_currentOffset, toCopy).CopyTo(buffer.Span);
                _currentOffset += toCopy;
                return toCopy;
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(MultiStreamChildStream<TId>));
            int offset = 0;
            while (offset < buffer.Length)
            {
                int chunkSize = Math.Min(buffer.Length - offset, _maxBodySize);
                await _sendAsync(_id, buffer.Slice(offset, chunkSize), cancellationToken).ConfigureAwait(false);
                offset += chunkSize;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                base.Dispose(disposing);
                return;
            }
            base.Dispose(disposing);
            if (disposing)
            {
                // Best-effort FIN (zero-length body) so the remote child can stop reading.
                // We don't await it: Dispose is sync, and even if the send fails the remote
                // will eventually observe EOF when the base stream closes.
                _ = SendFinAsync();
                _inbound.Writer.TryComplete();
                _onDispose(this);
            }
        }

        async Task SendFinAsync()
        {
            try
            {
                await _sendAsync(_id, ReadOnlyMemory<byte>.Empty, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Parent helper might already be disposed, or the base stream may be torn down.
                // Either way the remote will reach EOF; nothing useful to do here.
            }
        }
    }
}
#endif
