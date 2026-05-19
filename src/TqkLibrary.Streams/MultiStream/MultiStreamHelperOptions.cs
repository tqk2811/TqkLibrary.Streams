#if NET5_0_OR_GREATER
namespace TqkLibrary.Streams
{
    public sealed class MultiStreamHelperOptions
    {
        /// <summary>
        /// Maximum body size per packet. Writes larger than this are split into multiple packets.
        /// </summary>
        public int PackageBodyMaxSize { get; set; } = 1024;

        /// <summary>
        /// Approximate per-child receive buffer in bytes. When full, the reader loop blocks until
        /// the child consumer drains it - this means a slow child can stall the entire multiplexer
        /// (head-of-line blocking).
        /// </summary>
        public int PerChildBufferCapacity { get; set; } = 64 * 1024;

        /// <summary>
        /// Hard upper bound on a single packet body length, used to reject corrupted / malicious frames.
        /// </summary>
        public int MaxBodySize { get; set; } = 1 * 1024 * 1024;

        /// <summary>
        /// When true, packets addressed to an id with no registered child are dropped. When false,
        /// such packets fault the reader loop.
        /// </summary>
        public bool DiscardUnknownPackets { get; set; } = true;

        /// <summary>
        /// When true, the underlying base stream is disposed when the helper is disposed.
        /// </summary>
        public bool DisposeBaseStream { get; set; } = true;
    }
}
#endif
