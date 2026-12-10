using K4os.Compression.LZ4;
using LibHac.Common;
using LibHac.Common.FixedArrays;
using LibHac.Fs;
using LibHac.Loader;
using Ryujinx.Common.Logging;
using Ryujinx.HLE.HOS.Kernel.Memory;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ryujinx.HLE.Loaders.Executables
{
    partial class NsoExecutable : IExecutable
    {
        private const uint NsoMagic = 0x304f534e; // NSO0
        private const NsoHeader.Flag UseZbicCompression = (NsoHeader.Flag)(1 << 7);

        public byte[] Program { get; }
        public Span<byte> Text => Program.AsSpan((int)TextOffset, (int)TextSize);
        public Span<byte> Ro => Program.AsSpan((int)RoOffset, (int)RoSize);
        public Span<byte> Data => Program.AsSpan((int)DataOffset, (int)DataSize);

        public uint TextOffset { get; }
        public uint RoOffset { get; }
        public uint DataOffset { get; }
        public uint BssOffset => DataOffset + DataSize;

        public uint TextSize { get; }
        public uint RoSize { get; }
        public uint DataSize { get; }
        public uint BssSize { get; }

        public string Name;
        public Array32<byte> BuildId;

        [GeneratedRegex(@"[a-z]:[\\/][ -~]{5,}\.nss", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex ModuleRegex();
        [GeneratedRegex(@"sdk_version: ([0-9.]*)")]
        private static partial Regex FsSdkRegex();
        [GeneratedRegex(@"SDK MW[ -~]*")]
        private static partial Regex SdkMwRegex();

        public NsoExecutable(IStorage inStorage, string name = null)
        {
            Name = name;
            NsoHeader header = default;
            Span<byte> headerBytes = SpanHelpers.AsByteSpan(ref header);
            inStorage.GetSize(out long fileSize).ThrowIfFailure();
            if (fileSize < headerBytes.Length)
            {
                throw InvalidNso("truncated header");
            }
            inStorage.Read(0, headerBytes).ThrowIfFailure();
            if (header.Magic != NsoMagic)
            {
                throw InvalidNso("missing NSO0 magic");
            }

            TextOffset = header.TextMemoryOffset;
            RoOffset = header.RoMemoryOffset;
            DataOffset = header.DataMemoryOffset;
            TextSize = header.TextSize;
            RoSize = header.RoSize;
            DataSize = header.DataSize;
            BssSize = header.BssSize;
            BuildId = header.ModuleId;

            ulong imageSize = (ulong)DataOffset + DataSize;
            if (imageSize > (ulong)Array.MaxLength || imageSize + BssSize > uint.MaxValue - (KPageTableBase.PageSize - 1))
            {
                throw InvalidNso("image or BSS exceeds the mapped address range");
            }

            Span<uint> storedSizes = stackalloc uint[NsoHeader.SegmentCount];
            ulong memoryEnd = 0;
            bool useZbic = (header.Flags & UseZbicCompression) != 0;
            for (int index = 0; index < storedSizes.Length; index++)
            {
                NsoHeader.SegmentHeader segment = header.Segments[index];
                ulong segmentEnd = (ulong)segment.MemoryOffset + segment.Size;
                if (segmentEnd > imageSize || (segment.Size != 0 && segment.MemoryOffset < memoryEnd))
                {
                    throw InvalidNso($"{(NsoReader.SegmentType)index} segment overlaps another segment or exceeds the image");
                }
                if (segment.Size != 0)
                {
                    memoryEnd = segmentEnd;
                }

                bool compressed = IsCompressed(header.Flags, index);
                uint storedSize = compressed ? header.CompressedSizes[index] : segment.Size;
                ulong fileEnd = (ulong)segment.FileOffset + storedSize;
                if (storedSize > Array.MaxLength || fileEnd > (ulong)fileSize ||
                    (storedSize != 0 && segment.FileOffset < headerBytes.Length) ||
                    (storedSize == 0 && segment.Size != 0) ||
                    (compressed && !useZbic && storedSize > segment.Size))
                {
                    throw InvalidNso($"invalid {(NsoReader.SegmentType)index} segment file range or stored size");
                }
                for (int previous = 0; previous < index && storedSize != 0; previous++)
                {
                    uint previousStart = header.Segments[previous].FileOffset;
                    if (storedSizes[previous] != 0 && previousStart < fileEnd &&
                        segment.FileOffset < (ulong)previousStart + storedSizes[previous])
                    {
                        throw InvalidNso($"{(NsoReader.SegmentType)index} segment overlaps another segment in the file");
                    }
                }
                storedSizes[index] = storedSize;
            }

            Program = new byte[(int)imageSize];
            for (int index = 0; index < storedSizes.Length; index++)
            {
                ReadSection(inStorage, ref header, index, (int)storedSizes[index], useZbic);
            }

            PrintRoSectionInfo();
        }

        private static bool IsCompressed(NsoHeader.Flag flags, int index)
        {
            return ((uint)flags & (1u << index)) != 0;
        }

        private void ReadSection(IStorage storage, ref NsoHeader header, int index, int storedSize, bool useZbic)
        {
            NsoHeader.SegmentHeader segment = header.Segments[index];
            Span<byte> output = Program.AsSpan((int)segment.MemoryOffset, (int)segment.Size);
            if (IsCompressed(header.Flags, index) && storedSize != 0)
            {
                byte[] source = GC.AllocateUninitializedArray<byte>(storedSize);
                storage.Read(segment.FileOffset, source).ThrowIfFailure();
                bool decoded;
                try
                {
                    decoded = useZbic
                        ? ZbicDecoder.TryDecompress(source, output)
                        : LZ4Codec.Decode(source, output) == output.Length;
                }
                catch (DllNotFoundException exception) when (useZbic)
                {
                    throw new NotSupportedException("This build does not include the native NSO ZBIC decoder.", exception);
                }

                if (!decoded)
                {
                    throw InvalidNso($"{(NsoReader.SegmentType)index} segment has invalid {(useZbic ? "ZBIC" : "LZ4")} data or an incorrect decoded size");
                }
            }
            else if (!output.IsEmpty)
            {
                storage.Read(segment.FileOffset, output).ThrowIfFailure();
            }

            if (((uint)header.Flags & (8u << index)) != 0)
            {
                Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(output, hash);
                if (!hash.SequenceEqual(header.SegmentHashes[index].ItemsRo))
                {
                    throw InvalidNso($"{(NsoReader.SegmentType)index} segment SHA-256 does not match the header");
                }
            }
        }

        private InvalidDataException InvalidNso(string reason)
        {
            return new InvalidDataException($"Invalid NSO '{Name ?? "unnamed"}': {reason}.");
        }

        private void PrintRoSectionInfo()
        {
            if (Logger.Info == null)
            {
                return;
            }

            ReadOnlySpan<byte> ro = Ro;
            string rawTextBuffer = Encoding.ASCII.GetString(ro);
            StringBuilder stringBuilder = new();

            string modulePath = null;

            if (ro.Length >= 8 && BinaryPrimitives.ReadInt32LittleEndian(ro) == 0)
            {
                int length = BinaryPrimitives.ReadInt32LittleEndian(ro[4..]);
                if (length > 0 && length <= ro.Length - 8)
                {
                    modulePath = Encoding.UTF8.GetString(ro.Slice(8, length));
                }
            }

            if (string.IsNullOrEmpty(modulePath))
            {
                Match moduleMatch = ModuleRegex().Match(rawTextBuffer);
                if (moduleMatch.Success)
                {
                    modulePath = moduleMatch.Value;
                }
            }

            stringBuilder.AppendLine($"    Module: {modulePath}");

            Match fsSdkMatch = FsSdkRegex().Match(rawTextBuffer);
            if (fsSdkMatch.Success)
            {
                stringBuilder.AppendLine($"    FS SDK Version: {fsSdkMatch.Value.Replace("sdk_version: ", "")}");
            }

            MatchCollection sdkMwMatches = SdkMwRegex().Matches(rawTextBuffer);
            if (sdkMwMatches.Count != 0)
            {
                string libHeader = "    SDK Libraries: ";
                string libContent = string.Join($"\n{new string(' ', libHeader.Length)}", sdkMwMatches);

                stringBuilder.AppendLine($"{libHeader}{libContent}");
            }

            if (stringBuilder.Length > 0)
            {
                Logger.Info?.Print(LogClass.Loader, $"{Name}:\n{stringBuilder.ToString().TrimEnd('\r', '\n')}");
            }
        }
    }
}
