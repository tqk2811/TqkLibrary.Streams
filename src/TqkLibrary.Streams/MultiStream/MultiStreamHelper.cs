#if NET5_0_OR_GREATER
using System.Collections.Concurrent;

namespace TqkLibrary.Streams
{
    /// <summary>
    /// Multiplexes many logical streams (children) over a single physical <see cref="Stream"/> using
    /// a simple framed protocol: <c>[TId][Length:uint32 LE][Body]</c>. A zero-length body is the FIN
    /// frame for that child. Async-only.
    /// </summary>
    public sealed class MultiStreamHelper<TId> : IDisposable, IAsyncDisposable where TId : unmanaged
    {
        readonly Stream _baseStream;
        readonly MultiStreamHelperOptions _options;
        readonly ConcurrentDictionary<TId, MultiStreamChildStream<TId>> _children = new();
        readonly SemaphoreSlim _writeLock = new(1, 1);
        readonly CancellationTokenSource _readerCts = new();
        readonly Task _readerLoop;
        int _disposed;

        /// <summary>
        /// Wraps <paramref name="baseStream"/> as a multiplexer and starts the background reader
        /// loop. Both peers must construct a helper over the bidirectional channel they share for
        /// frames to be exchanged.
        /// </summary>
        /// <param name="baseStream">Bidirectional channel (TCP socket, named pipe, in-memory pipe, ...).</param>
        /// <param name="options">Tuning parameters; defaults are sensible for small messages.</param>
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

            _readerLoop = Task.Run(() => RunReaderLoopAsync(_readerCts.Token));
        }

        /// <summary>
        /// Completes when the reader loop exits - cleanly on base-stream EOF or on cancellation,
        /// or faulted with the exception that stopped it (malformed frame, IO error, etc.).
        /// </summary>
        public Task Completion => _readerLoop;

        /// <summary>
        /// Registers a new child stream under <paramref name="id"/> and returns it. The remote peer
        /// must register a child under the same id (in either order) for round-tripping to work.
        /// </summary>
        /// <exception cref="InvalidOperationException">An id is already registered.</exception>
        /// <exception cref="ObjectDisposedException">The helper has been disposed.</exception>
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
                // Discard the unregistered child without sending FIN: the FIN would carry the same
                // id and make the remote peer end the live child already registered under it.
                child.Abandon();
                throw new InvalidOperationException($"A child stream is already registered for id '{id}'.");
            }
            return child;
        }

        /// <summary>
        /// Removes the child for <paramref name="id"/> from the registry without disposing it.
        /// The child's inbound side is completed (its reads return 0 once buffered data is drained)
        /// because no further packets can be routed to it. No FIN is sent; prefer disposing the
        /// child directly so the FIN frame is sent to the peer.
        /// </summary>
        /// <returns>true if a child was removed; false if no child was registered for the id.</returns>
        public bool Unregister(TId id)
        {
            if (!_children.TryRemove(id, out var child)) return false;
            child.CompleteInbound();
            return true;
        }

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

        async Task RunReaderLoopAsync(CancellationToken cancellationToken)
        {
            byte[] header = new byte[MultiStreamFrame<TId>.HeaderSize];
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    if (!await ReadExactlyAsync(_baseStream, header, header.Length, cancellationToken).ConfigureAwait(false))
                        break; // clean EOF at packet boundary

                    MultiStreamFrame<TId>.ReadHeader(header, out TId id, out uint bodyLength);
                    if (bodyLength > _options.MaxBodySize)
                        throw new InvalidDataException($"Packet for id '{id}' has body length {bodyLength} > MaxBodySize {_options.MaxBodySize}");

                    byte[] body = bodyLength == 0 ? Array.Empty<byte>() : new byte[bodyLength];
                    if (bodyLength > 0 &&
                        !await ReadExactlyAsync(_baseStream, body, (int)bodyLength, cancellationToken).ConfigureAwait(false))
                    {
                        throw new EndOfStreamException("Base stream ended before packet body");
                    }

                    if (_children.TryGetValue(id, out var child))
                    {
                        if (bodyLength == 0)
                        {
                            // Remote FIN for this child: the remote half won't send more. Complete
                            // the local inbound channel so ReadAsync returns 0 once drained. The
                            // child stays registered because the local consumer may still own and
                            // write to it.
                            child.CompleteInbound();
                        }
                        else
                        {
                            await child.DeliverAsync(body, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    else if (!_options.DiscardUnknownPackets)
                    {
                        throw new InvalidOperationException(
                            $"Received packet for unregistered id '{id}' and DiscardUnknownPackets=false");
                    }
                    // else: discard body silently
                }
                CompleteAllChildren(null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CompleteAllChildren(null);
            }
            catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
            {
                CompleteAllChildren(null);
            }
            catch (Exception ex)
            {
                CompleteAllChildren(ex);
                throw;
            }
        }

        void CompleteAllChildren(Exception? error)
        {
            foreach (var child in _children.Values)
                child.CompleteInbound(error);
        }

        static async ValueTask<bool> ReadExactlyAsync(Stream stream, byte[] buffer, int count, CancellationToken cancellationToken)
        {
            int total = 0;
            while (total < count)
            {
                int n = await stream.ReadAsync(buffer.AsMemory(total, count - total), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    if (total == 0) return false; // clean EOF before any byte
                    throw new EndOfStreamException($"Base stream ended after {total}/{count} bytes");
                }
                total += n;
            }
            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _readerCts.Cancel(); } catch { /* CTS already disposed */ }
            if (_options.DisposeBaseStream) _baseStream.Dispose();
            // Cancelling the CTS and disposing the base stream both unblock the reader loop;
            // wait briefly for it to exit so children's CompleteInbound has actually fired.
            try { _readerLoop.Wait(TimeSpan.FromSeconds(5)); } catch { /* fault swallowed - loop done */ }
            CompleteAllChildren(null);
            _children.Clear();
            _readerCts.Dispose();
            _writeLock.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _readerCts.Cancel(); } catch { }
            if (_options.DisposeBaseStream) await _baseStream.DisposeAsync().ConfigureAwait(false);
            try { await _readerLoop.ConfigureAwait(false); } catch { }
            CompleteAllChildren(null);
            _children.Clear();
            _readerCts.Dispose();
            _writeLock.Dispose();
        }
    }
}
#endif
