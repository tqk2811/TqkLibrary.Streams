using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace TqkLibrary.Streams
{
    /// <summary>
    /// send and received multi stream in one stream
    /// </summary>
    /// <typeparam name="TId"></typeparam>
    public class MultiStreamHelper<TId>
            where TId : struct
    {
        public uint PackageBodyMaxSize { get; set; } = 1024;

        readonly Stream _baseStream;
        readonly Dictionary<TId, Stream> _streams = new Dictionary<TId, Stream>();
        readonly uint _packageHeaderSize;
        public MultiStreamHelper(Stream baseStream)
        {
            this._baseStream = baseStream ?? throw new ArgumentNullException(nameof(baseStream));
            this._packageHeaderSize = (uint)Marshal.SizeOf<TId>() + 4;
        }

        public void Register(TId id, Stream stream)
        {
            if (_streams.ContainsKey(id))
                throw new InvalidOperationException($"that id {id} was registed");
            _streams[id] = stream;

        }






        class ChildStream : BaseInheritStream
        {
            public ChildStream(Stream baseStream, bool disposeBaseStream = true) : base(baseStream, disposeBaseStream)
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return base.Read(buffer, offset, count);
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                base.Write(buffer, offset, count);
            }
        }
    }
}
