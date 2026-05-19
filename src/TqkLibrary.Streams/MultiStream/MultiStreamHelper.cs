#if NET5_0_OR_GREATER
using System.Collections.Concurrent;

namespace TqkLibrary.Streams
{
    /// <summary>
    /// Multiplexes many logical streams (children) over a single physical <see cref="Stream"/> using
    /// a simple framed protocol: <c>[TId][Length:uint32 LE][Body]</c>. A zero-length body is the FIN
    /// frame for that child. Async-only.
    /// </summary>
    public sealed class MultiStreamHelper<TId> : IDisposable where TId : unmanaged
    {
        readonly Stream _baseStream;
        readonly MultiStreamHelperOptions _options;
        readonly ConcurrentDictionary<TId, MultiStreamChildStream<TId>> _children = new();
        readonly SemaphoreSlim _writeLock = new(1, 1);
        int _disposed;

        public MultiStreamHelper(Stream baseStream, MultiStreamHelperOptions? options = null)
        {
            _baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            _options = options ?? new MultiStreamHelperOptions();
            if (_options.PackageBodyMaxSize <= 0)
                throw new ArgumentException($"{nameof(MultiStreamHelperOptions.PackageBodyMaxSize)} must be > 0", nameof(options));
            if (_options.PerChildBufferCapacity <= 0)
                throw new ArgumentException($"{nameof(MultiStreamHelperOptions.PerChildBufferCapacity)} must be > 0", nameof(options));
            if (_options.MaxBodySize < _options.PackageBodyMaxSize)
                throw new ArgumentException($"{nameof(MultiStreamHelperOptions.MaxBodySize)} must be >= {nameof(MultiStreamHelperOptions.PackageBodyMaxSize)}", nameof(options));
        }

        public MultiStreamChildStream<TId> CreateChildStream(TId id)
        {
            ThrowIfDisposed();
            var child = new MultiStreamChildStream<TId>(
                id,
                SendChunkAsync,
                OnChildDisposed,
                _options.PackageBodyMaxSize,
                _options.PerChildBufferCapacity);
            if (!_children.TryAdd(id, child))
            {
                child.Dispose();
                throw new InvalidOperationException($"A child stream is already registered for id '{id}'.");
            }
            return child;
        }

        public bool Unregister(TId id) => _children.TryRemove(id, out _);

        void OnChildDisposed(MultiStreamChildStream<TId> child)
            => _children.TryRemove(new KeyValuePair<TId, MultiStreamChildStream<TId>>(child.Id, child));

        async ValueTask SendChunkAsync(TId id, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            byte[] header = new byte[MultiStreamFrame<TId>.HeaderSize];
            MultiStreamFrame<TId>.WriteHeader(header, id, (uint)body.Length);
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _baseStream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                if (body.Length > 0)
                    await _baseStream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposed) != 0)
                throw new ObjectDisposedException(nameof(MultiStreamHelper<TId>));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            foreach (var child in _children.Values)
                child.CompleteInbound();
            _children.Clear();
            _writeLock.Dispose();
            if (_options.DisposeBaseStream) _baseStream.Dispose();
        }
    }
}
#endif
