using LibHac.Fs;
using NUnit.Framework;
using Ryujinx.HLE.Loaders.Executables;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Ryujinx.Tests.Loader
{
    public class NsoExecutableTests
    {
        private const int HeaderSize = 0x100;
        private const int ZbicTextSize = 147996;
        private const uint CompressText = 1;
        private const uint HashSegments = 0x38;
        private const uint UseZbic = 0x80;
        private static readonly byte[] ZbicTextHash = Convert.FromHexString("63a9516f2d1f46aede8689452de0299a29e0c672f7a973b670902ccd2d263800");
        private static readonly byte[] Lz4Text = [0x1f, 0x41, 1, 0, 44, 0x50, 0x45, 0x4e, 0x44, 0x21, 0x21];

        [Test]
        [Platform(Include = "MacOsX,Linux")]
        public void LoadsZbicWithUncompressedSections()
        {
            byte[] nso = MakeNso(ReadZbicFrame(), ZbicTextSize, ZbicTextHash, CompressText | HashSegments | UseZbic);

            using MemoryStorage storage = new(nso);
            NsoExecutable executable = new(storage, "synthetic");

            Assert.That(executable.TextSize, Is.EqualTo(ZbicTextSize));
            Assert.That(SHA256.HashData(executable.Text), Is.EqualTo(ZbicTextHash));
            Assert.That(executable.Ro.ToArray(), Is.EqualTo("ro"u8.ToArray()));
            Assert.That(executable.Data.ToArray(), Is.EqualTo("data"u8.ToArray()));
            Assert.That(executable.BssOffset, Is.EqualTo(executable.DataOffset + 4));
            Assert.That(executable.BssSize, Is.EqualTo(0x40));
            Assert.That(executable.BuildId.ItemsRo[0], Is.EqualTo(0x7e));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LoadsLegacyText(bool compressed)
        {
            byte[] expected = Enumerable.Repeat((byte)'A', 64).Concat("END!!"u8.ToArray()).ToArray();
            uint flags = HashSegments | (compressed ? CompressText : 0);
            byte[] nso = MakeNso(compressed ? Lz4Text : expected, expected.Length, SHA256.HashData(expected), flags);

            using MemoryStorage storage = new(nso);
            NsoExecutable executable = new(storage);

            Assert.That(executable.Text.ToArray(), Is.EqualTo(expected));
            Assert.That(executable.Data.ToArray(), Is.EqualTo("data"u8.ToArray()));
        }

        [TestCase(68)]
        [TestCase(70)]
        public void RejectsIncorrectLz4OutputLength(int claimedLength)
        {
            byte[] nso = MakeNso(Lz4Text, claimedLength, new byte[32], CompressText);

            AssertRejected(nso, "LZ4");
        }

        [Test]
        [Platform(Include = "MacOsX,Linux")]
        public void RejectsIncorrectZbicOutputLength()
        {
            byte[] nso = MakeNso(ReadZbicFrame(), ZbicTextSize + 1, ZbicTextHash, CompressText | UseZbic);

            AssertRejected(nso, "ZBIC");
        }

        [TestCase("truncated")]
        [TestCase("trailing")]
        [TestCase("magic")]
        [Platform(Include = "MacOsX,Linux")]
        public void RejectsInvalidZbicFrame(string invalidity)
        {
            byte[] frame = ReadZbicFrame();
            switch (invalidity)
            {
                case "truncated": Array.Resize(ref frame, frame.Length - 1); break;
                case "trailing": Array.Resize(ref frame, frame.Length + 1); break;
                case "magic": frame[0] = 0; break;
            }

            AssertRejected(MakeNso(frame, ZbicTextSize, ZbicTextHash, CompressText | UseZbic), "ZBIC");
        }

        [Test]
        [Platform(Include = "MacOsX,Linux")]
        public void RejectsZbicWithWrongSectionHash()
        {
            byte[] nso = MakeNso(ReadZbicFrame(), ZbicTextSize, new byte[32], CompressText | HashSegments | UseZbic);

            AssertRejected(nso, "SHA-256");
        }

        [TestCase(0x00, 0u, "NSO0")]
        [TestCase(0x10, 0xfffffff0u, "file range")]
        [TestCase(0x20, (uint)HeaderSize, "overlaps another segment in the file")]
        [TestCase(0x24, 2u, "overlaps another segment or exceeds the image")]
        [TestCase(0x34, 0xffffffffu, "mapped address range")]
        [TestCase(0x3c, 0xffffffffu, "BSS")]
        public void RejectsInvalidNsoBounds(int field, uint value, string message)
        {
            byte[] text = "text"u8.ToArray();
            byte[] nso = MakeNso(text, text.Length, SHA256.HashData(text), HashSegments);
            Write32(nso, field, value);

            AssertRejected(nso, message);
        }

        private static void AssertRejected(byte[] nso, string message)
        {
            using MemoryStorage storage = new(nso);
            Assert.That(() => new NsoExecutable(storage), Throws.TypeOf<InvalidDataException>().With.Message.Contains(message));
        }

        private static byte[] ReadZbicFrame()
        {
            using Stream fixture = typeof(NsoExecutableTests).Assembly.GetManifestResourceStream("SyntheticNso.zbic");
            byte[] frame = new byte[(int)fixture.Length];
            fixture.ReadExactly(frame);
            return frame;
        }

        private static byte[] MakeNso(byte[] text, int textSize, byte[] textHash, uint flags)
        {
            byte[][] segments = [text, "ro"u8.ToArray(), "data"u8.ToArray()];
            int fileOffset = HeaderSize;
            uint memoryOffset = 0;
            byte[] nso = new byte[fileOffset + segments.Sum(segment => segment.Length)];
            "NSO0"u8.CopyTo(nso);
            Write32(nso, 0x0c, flags);
            Write32(nso, 0x3c, 0x40);
            nso[0x40] = 0x7e;
            for (int i = 0; i < segments.Length; i++)
            {
                byte[] bytes = segments[i];
                uint decodedSize = (uint)(i == 0 ? textSize : bytes.Length);
                int offset = 0x10 + i * 0x10;
                Write32(nso, offset, (uint)fileOffset);
                Write32(nso, offset + 4, memoryOffset);
                Write32(nso, offset + 8, decodedSize);
                Write32(nso, 0x60 + i * 4, (uint)bytes.Length);
                (i == 0 ? textHash : SHA256.HashData(bytes)).CopyTo(nso, 0xa0 + i * 0x20);
                bytes.CopyTo(nso, fileOffset);
                fileOffset += bytes.Length;
                memoryOffset += (decodedSize + 0xfff) & ~0xfffu;
            }
            return nso;
        }

        private static void Write32(Span<byte> bytes, int index, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[index..], value);
        }
    }
}
