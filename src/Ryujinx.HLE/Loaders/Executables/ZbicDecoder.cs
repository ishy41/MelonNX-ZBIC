using System;
using System.Runtime.InteropServices;

namespace Ryujinx.HLE.Loaders.Executables
{
    internal static partial class ZbicDecoder
    {
        public static unsafe bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            fixed (byte* sourcePointer = source)
            fixed (byte* destinationPointer = destination)
            {
                return Decompress(sourcePointer, (nuint)source.Length, destinationPointer, (nuint)destination.Length) != 0;
            }
        }

        [LibraryImport("ryujinx_zbic", EntryPoint = "ryujinx_zbic_decompress")]
        private static unsafe partial int Decompress(byte* source, nuint sourceSize, byte* destination, nuint destinationSize);
    }
}
