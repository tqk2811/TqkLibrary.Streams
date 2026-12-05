#if NET5_0_OR_GREATER
using System.IO.Pipelines;
using System.Text;
using TqkLibrary.Streams;

namespace TestStreams
{
    [TestClass]
    public sealed class Test_MultiStreamHelper
    {
        static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

        // Pairs the readable side of pipe X with the writable side of pipe Y so that two such
        // wrappers form a bidirectional channel: bytes written on A appear on B's reader and vice
        // versa. Used to bridge two MultiStreamHelper instances in-process.
        sealed class DuplexStream : Stream
        {
            readonly Stream _readSide;
            readonly Stream _writeSide;
            public DuplexStream(Stream readSide, Stream writeSide)
            {
                _readSide = readSide;
                _writeSide = writeSide;
            }
            public override bool CanRead => true;
            public override bool CanWrite => true;
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() => _writeSide.Flush();
            public override Task FlushAsync(CancellationToken cancellationToken) => _writeSide.FlushAsync(cancellationToken);
            public override int Read(byte[] buffer, int offset, int count) => _readSide.Read(buffer, offset, count);
            public override int Read(Span<byte> buffer) => _readSide.Read(buffer);
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => _readSide.ReadAsync(buffer, offset, count, cancellationToken);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => _readSide.ReadAsync(buffer, cancellationToken);
            public override void Write(byte[] buffer, int offset, int count) => _writeSide.Write(buffer, offset, count);
            public override void Write(ReadOnlySpan<byte> buffer) => _writeSide.Write(buffer);
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => _writeSide.WriteAsync(buffer, offset, count, cancellationToken);
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
                => _writeSide.WriteAsync(buffer, cancellationToken);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing)
                {
                    _readSide.Dispose();
                    _writeSide.Dispose();
                }
            }
        }

        static (Stream a, Stream b) CreateDuplexPipePair()
        {
            var aToB = new Pipe();
            var bToA = new Pipe();
            var a = new DuplexStream(bToA.Reader.AsStream(), aToB.Writer.AsStream());
            var b = new DuplexStream(aToB.Reader.AsStream(), bToA.Writer.AsStream());
            return (a, b);
        }

        static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken cancellationToken = default)
        {
            var buf = new byte[count];
            int total = 0;
            while (total < count)
            {
                int n = await stream.ReadAsync(buf.AsMemory(total, count - total), cancellationToken);
                if (n == 0) throw new EndOfStreamException($"EOF after {total}/{count} bytes");
                total += n;
            }
            return buf;
        }

        [TestMethod]
        public async Task RoundTrip_SmallPayload()
        {
            var (sa, sb) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb);

            using var childA = a.CreateChildStream(1);
            using var childB = b.CreateChildStream(1);

            byte[] payload = Encoding.UTF8.GetBytes("hello multiplexer");
            await childA.WriteAsync(payload);
            byte[] received = await ReadExactAsync(childB, payload.Length).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(payload, received);
        }

        [TestMethod]
        public async Task RoundTrip_PayloadLargerThanMaxBodySize()
        {
            var (sa, sb) = CreateDuplexPipePair();
            var options = new MultiStreamHelperOptions { PackageBodyMaxSize = 100 };
            await using var a = new MultiStreamHelper<byte>(sa, options);
            await using var b = new MultiStreamHelper<byte>(sb, options);

            using var childA = a.CreateChildStream(1);
            using var childB = b.CreateChildStream(1);

            byte[] payload = new byte[3000];
            new Random(42).NextBytes(payload);
            await childA.WriteAsync(payload);
            byte[] received = await ReadExactAsync(childB, payload.Length).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(payload, received);
        }

        [TestMethod]
        public async Task Concurrent_TwoChildren_NoInterleave()
        {
            var (sa, sb) = CreateDuplexPipePair();
            var options = new MultiStreamHelperOptions { PackageBodyMaxSize = 64 };
            await using var a = new MultiStreamHelper<byte>(sa, options);
            await using var b = new MultiStreamHelper<byte>(sb, options);

            using var childA1 = a.CreateChildStream(1);
            using var childA2 = a.CreateChildStream(2);
            using var childB1 = b.CreateChildStream(1);
            using var childB2 = b.CreateChildStream(2);

            byte[] payload1 = new byte[5000];
            byte[] payload2 = new byte[5000];
            new Random(1).NextBytes(payload1);
            new Random(2).NextBytes(payload2);

            await Task.WhenAll(
                childA1.WriteAsync(payload1).AsTask(),
                childA2.WriteAsync(payload2).AsTask());

            byte[] r1 = await ReadExactAsync(childB1, payload1.Length).WaitAsync(TestTimeout);
            byte[] r2 = await ReadExactAsync(childB2, payload2.Length).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(payload1, r1);
            CollectionAssert.AreEqual(payload2, r2);
        }

        [TestMethod]
        public void Duplicate_Register_Throws()
        {
            var (sa, _) = CreateDuplexPipePair();
            using var a = new MultiStreamHelper<byte>(sa);
            a.CreateChildStream(1);
            Assert.ThrowsException<InvalidOperationException>(() => a.CreateChildStream(1));
        }

        [TestMethod]
        public async Task Duplicate_Register_DoesNotSendFinForLiveChild()
        {
            var (sa, sb) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb);

            using var childA = a.CreateChildStream(1);
            using var childB = b.CreateChildStream(1);
            Assert.ThrowsException<InvalidOperationException>(() => a.CreateChildStream(1));

            byte[] payload = new byte[] { 1, 2, 3 };
            await childA.WriteAsync(payload);
            byte[] received = await ReadExactAsync(childB, payload.Length).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(payload, received);
        }

        [TestMethod]
        public async Task Unregister_CompletesChildInbound()
        {
            var (sa, _) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            using var child = a.CreateChildStream(3);

            Assert.IsTrue(a.Unregister(3));
            int n = await child.ReadAsync(new byte[10]).AsTask().WaitAsync(TestTimeout);
            Assert.AreEqual(0, n);
        }

        [TestMethod]
        public async Task ChildDispose_SendsFin_RemoteSeesEof()
        {
            var (sa, sb) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb);

            using var childA = a.CreateChildStream(7);
            using var childB = b.CreateChildStream(7);

            childA.Dispose();
            byte[] buf = new byte[10];
            int n = await childB.ReadAsync(buf).AsTask().WaitAsync(TestTimeout);
            Assert.AreEqual(0, n);
        }

        [TestMethod]
        public async Task HelperDispose_PropagatesEofToChildren()
        {
            var (sa, sb) = CreateDuplexPipePair();
            var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb);
            using var childB = b.CreateChildStream(1);

            a.Dispose();
            byte[] buf = new byte[10];
            int n = await childB.ReadAsync(buf).AsTask().WaitAsync(TestTimeout);
            Assert.AreEqual(0, n);
        }

        [TestMethod]
        public async Task UnknownId_Discarded_LoopKeepsRunning()
        {
            var (sa, sb) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb);

            using var childA_unknown = a.CreateChildStream(5);
            using var childA1 = a.CreateChildStream(1);
            using var childB1 = b.CreateChildStream(1);

            // B never registers id 5 -> reader should drop the packet and continue draining frames.
            await childA_unknown.WriteAsync(new byte[] { 1, 2, 3 });
            await childA1.WriteAsync(new byte[] { 4, 5, 6 });

            byte[] received = await ReadExactAsync(childB1, 3).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(new byte[] { 4, 5, 6 }, received);
        }

        [TestMethod]
        public async Task UnknownId_Throws_WhenDiscardDisabled()
        {
            var (sa, sb) = CreateDuplexPipePair();
            await using var a = new MultiStreamHelper<byte>(sa);
            await using var b = new MultiStreamHelper<byte>(sb,
                new MultiStreamHelperOptions { DiscardUnknownPackets = false });

            using var childA_unknown = a.CreateChildStream(5);
            await childA_unknown.WriteAsync(new byte[] { 1, 2, 3 });

            await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => b.Completion.WaitAsync(TestTimeout));
        }

        [TestMethod]
        public async Task ChildDisposedWhileReaderBlocked_OtherChildrenKeepWorking()
        {
            var (sa, sb) = CreateDuplexPipePair();
            var options = new MultiStreamHelperOptions { PackageBodyMaxSize = 16, PerChildBufferCapacity = 16 };
            await using var a = new MultiStreamHelper<byte>(sa, options);
            await using var b = new MultiStreamHelper<byte>(sb, options);

            using var childA1 = a.CreateChildStream(1);
            using var childA2 = a.CreateChildStream(2);
            var childB1 = b.CreateChildStream(1);
            using var childB2 = b.CreateChildStream(2);

            // Inbound capacity of childB1 is one packet and nobody reads it, so B's reader loop
            // blocks on backpressure while delivering the extra packets.
            for (int i = 0; i < 3; i++)
                await childA1.WriteAsync(new byte[16]);
            await Task.Delay(200);

            childB1.Dispose();

            byte[] payload = new byte[] { 7, 8, 9 };
            await childA2.WriteAsync(payload);
            byte[] received = await ReadExactAsync(childB2, payload.Length).WaitAsync(TestTimeout);
            CollectionAssert.AreEqual(payload, received);
            Assert.IsFalse(b.Completion.IsCompleted);
        }
    }
}
#endif
