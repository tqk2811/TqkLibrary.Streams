using System;
using TqkLibrary.Streams.ThrottlingHelpers;

// CS0809: intentional - the [Obsolete] markers steer callers away from sync / BeginXxx overloads
// that throttling cannot honor, even though Stream's originals are not obsolete.
#pragma warning disable CS0809
namespace TqkLibrary.Streams
{
    public class ThrottlingStream : BaseInheritStream
    {
        public ThrottlingConfigure Configure { get; } = new();

        public ThrottlingStream(Stream baseStream, bool disposeBaseStream = true) : base(baseStream, disposeBaseStream)
        {
        }
        public ThrottlingStream(ThrottlingConfigure configure, Stream baseStream, bool disposeBaseStream = true) : base(baseStream, disposeBaseStream)
        {
            this.Configure = configure ?? throw new ArgumentNullException(nameof(configure));
        }




        // Minimum sleep when waiting for quota to refill, so DelayStep=0 (default) doesn't busy-loop the CPU.
        const int MinThrottleDelayMs = 10;

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return 0;

            int calcCount = 0;
            while (true)
            {
                calcCount = Configure.CalcRead(count);
                if (calcCount == 0)
                    await Task.Delay(Math.Max(MinThrottleDelayMs, (int)Math.Min(Configure.DelayStep, 1000)), cancellationToken);
                else
                    break;
            }
            int bytes_read = await _baseStream.ReadAsync(buffer, offset, calcCount, cancellationToken);
            Configure.UpdateRealRead(calcCount, bytes_read);
            return bytes_read;
        }
        //ReadAsync -> BeginRead/EndRead -> Read
        [Obsolete]
        public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
            => throw new NotSupportedException();
        [Obsolete]
        public override int EndRead(IAsyncResult asyncResult)
            => throw new NotSupportedException();
        [Obsolete]
        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();//mustbe delay, can't add -> so BeginRead/EndRead must exclude
#if NET5_0_OR_GREATER
        [Obsolete]
        public override int Read(Span<byte> buffer)
            => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.Length <= 0) return 0;

            int calcCount;
            while (true)
            {
                calcCount = Configure.CalcRead(buffer.Length);
                if (calcCount == 0)
                    await Task.Delay(Math.Max(MinThrottleDelayMs, (int)Math.Min(Configure.DelayStep, 1000)), cancellationToken);
                else
                    break;
            }
            int bytes_read = await _baseStream.ReadAsync(buffer.Slice(0, calcCount), cancellationToken);
            Configure.UpdateRealRead(calcCount, bytes_read);
            return bytes_read;
        }
#endif






        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
        {
            while (count > 0)
            {
                int stepCount = Configure.CalcWrite(count);
                if (stepCount > 0)
                {
                    await _baseStream.WriteAsync(buffer, offset, stepCount, cancellationToken);

                    offset += stepCount;
                    count -= stepCount;
                    if (count == 0) break;
                }
                await Task.Delay(Math.Max(MinThrottleDelayMs, (int)Math.Min(Configure.DelayStep, 1000)), cancellationToken);
            }
        }
        [Obsolete]
        public override IAsyncResult BeginWrite(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state)
            => throw new NotSupportedException();
        [Obsolete]
        public override void EndWrite(IAsyncResult asyncResult)
            => throw new NotSupportedException();
        [Obsolete]
        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();//mustbe delay, can't add -> so BeginWrite/EndWrite must exclude
#if NET5_0_OR_GREATER
        [Obsolete]
        public override void Write(ReadOnlySpan<byte> buffer)
            => throw new NotSupportedException();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int offset = 0;
            int count = buffer.Length;
            while (count > 0)
            {
                int stepCount = Configure.CalcWrite(count);
                if (stepCount > 0)
                {
                    await _baseStream.WriteAsync(buffer.Slice(offset, stepCount), cancellationToken);

                    offset += stepCount;
                    count -= stepCount;
                    if (count == 0) break;
                }
                await Task.Delay(Math.Max(MinThrottleDelayMs, (int)Math.Min(Configure.DelayStep, 1000)), cancellationToken);
            }
        }
#endif
    }
}
#pragma warning restore CS0809
