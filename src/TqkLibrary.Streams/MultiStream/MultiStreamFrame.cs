#if NET5_0_OR_GREATER
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TqkLibrary.Streams
{
    // Wire format per packet:
    //   [TId : Unsafe.SizeOf<TId>() bytes][Length : uint32 little-endian][Body : Length bytes]
    // A zero-length body is a FIN frame signaling that the sender closed its half of the child.
    internal static class MultiStreamFrame<TId> where TId : unmanaged
    {
        public static readonly int IdSize = Unsafe.SizeOf<TId>();
        public static readonly int HeaderSize = IdSize + sizeof(uint);

        public static void WriteHeader(Span<byte> destination, TId id, uint bodyLength)
        {
            if (destination.Length < HeaderSize)
                throw new ArgumentException($"destination must be at least {HeaderSize} bytes", nameof(destination));
            Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(destination), id);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(IdSize), bodyLength);
        }

        public static void ReadHeader(ReadOnlySpan<byte> source, out TId id, out uint bodyLength)
        {
            if (source.Length < HeaderSize)
                throw new ArgumentException($"source must be at least {HeaderSize} bytes", nameof(source));
            id = Unsafe.ReadUnaligned<TId>(ref MemoryMarshal.GetReference(source));
            bodyLength = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(IdSize));
        }
    }
}
#endif
