using System;
using System.Collections.Generic;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>
    /// Corrects the checksum of a P04 or P04 early image (256 KiB or 512 KiB) in place. Mirrors PCM Hammer's FileValidator.ValidateRangeP04,
    /// so a corrected file is one that validator accepts:
    /// <list type="bullet">
    /// <item>One checksum for the whole file: the 32-bit sum of its 16-bit big-endian words, stored as 4 bytes (not a two's complement).</item>
    /// <item>Where it is stored is found by searching the code for the instructions that read it (an idea from Universal Patcher).</item>
    /// <item>The sum leaves out its own 4 bytes and the OS id 6 bytes from the end. A 512 KiB image whose last two bytes are FF FF keeps its
    /// OS id at 0x7FFF8 instead, and leaves that out.</item>
    /// <item>A 512 KiB image leaves out the parameter block, 0x4000-0x7FFF, when it has one (1998 and later). PCM Hammer accepts either sum,
    /// trying the one without the parameter block first.</item>
    /// <item>P05 and P05b images (1 MiB) use the same scheme: their code has a different pattern before the checksum's address, and they
    /// always leave out 0x4000-0xFFFF. (A P05c is laid out differently; see <see cref="SimpleChecksums.CorrectP05c"/>.)</item>
    /// </list>
    /// The caller has already identified the image as a P04, P04 early, P05 or P05b (PCM Hammer's FileValidator does that).
    /// </summary>
    public static class P04Checksum
    {
        private const int Size256 = 256 * 1024;
        private const int Size512 = 512 * 1024;
        private const int Size1024 = 1024 * 1024;

        /// <summary>
        /// Corrects the whole-file checksum in place and returns one status line. A file whose stored sum already matches is left byte for
        /// byte as it was. When the image cannot be corrected (wrong size, no checksum pointer found), nothing is changed and the line says
        /// "not corrected".
        /// </summary>
        public static CorrectionResult Correct(byte[] image)
        {
            if (image.Length != Size256 && image.Length != Size512 && image.Length != Size1024)
            {
                return CorrectionResult.Of(new CorrectionLine(
                    $"Whole file: not corrected, a P04 image is 256 or 512 KiB (a P05 1 MiB) and this is {image.Length} bytes.",
                    CorrectionOutcome.Failed));
            }

            if (!TryFindSumAddress(image, out uint sumAddress))
            {
                return CorrectionResult.Of(new CorrectionLine(
                    "Whole file: not corrected, the checksum pointer was not found in the code.",
                    CorrectionOutcome.Failed));
            }

            uint stored = ReadUInt32BE(image, sumAddress);

            // PCM Hammer accepts the sum with or without the parameter block (512 KiB only). If either matches, the file is already good.
            uint withoutParamBlock = Sum(image, sumAddress, skipParamBlock: true);
            uint withParamBlock = image.Length == Size512 ? Sum(image, sumAddress, skipParamBlock: false) : withoutParamBlock;
            if (stored == withoutParamBlock || stored == withParamBlock)
            {
                return CorrectionResult.Of(new CorrectionLine($"Whole file @ 0x{sumAddress:X5}: OK (unchanged)", CorrectionOutcome.Unchanged));
            }

            // Otherwise keep the file's own kind: leave out the parameter block when the file has one. PCM Hammer's own test: in a 1998 and
            // later image one half of 0x4000-0x7FFF is erased (all FF) while the other holds the block. In a 1997 image both halves hold data.
            bool skipParamBlock = image.Length == Size512 && HasParamBlock(image);
            uint needed = skipParamBlock ? withoutParamBlock : withParamBlock;

            WriteUInt32BE(image, sumAddress, needed);

            // The stored sum must not be part of what it sums (an odd or misplaced pointer would make it so). Undo rather than save a wrong sum.
            if (Sum(image, sumAddress, skipParamBlock) != needed)
            {
                WriteUInt32BE(image, sumAddress, stored);
                return CorrectionResult.Of(new CorrectionLine(
                    $"Whole file @ 0x{sumAddress:X5}: not corrected, the checksum would cover its own bytes.",
                    CorrectionOutcome.Failed));
            }

            return CorrectionResult.Of(new CorrectionLine(
                $"Whole file @ 0x{sumAddress:X5}: fixed 0x{stored:X8} → 0x{needed:X8}",
                CorrectionOutcome.Fixed));
        }

        /// <summary>Where the checksum is stored: the address the code that checks it reads from. The same pattern PCM Hammer searches for.</summary>
        public static bool TryFindSumAddress(byte[] image, out uint sumAddress)
        {
            sumAddress = 0;
            if (image.Length == Size1024)
            {
                // P05 and P05b: E0 8A E0 8A 28 38 ?? ?? 98 82 C6 87, the checksum's address 16 bytes in.
                for (int i = 0; i + 19 < image.Length; i++)
                {
                    if (image[i] == 0xE0 && image[i + 1] == 0x8A && image[i + 2] == 0xE0 && image[i + 3] == 0x8A &&
                        image[i + 4] == 0x28 && image[i + 5] == 0x38 &&
                        image[i + 8] == 0x98 && image[i + 9] == 0x82 && image[i + 10] == 0xC6 && image[i + 11] == 0x87)
                    {
                        sumAddress = ReadUInt32BE(image, (uint)i + 16);
                        return (long)sumAddress + 3 < image.Length;
                    }
                }

                return false;
            }

            for (int i = 0; i + 19 < image.Length; i++)
            {
                if (image[i] == 0x3C &&
                    image[i + 1] == 0x00 &&
                    image[i + 2] == 0x00 &&
                    image[i + 3] == 0xFF &&
                    image[i + 4] == 0xFF &&
                    (image[i + 5] == 0xC0 || image[i + 5] == 0xC6) &&
                    (image[i + 6] == 0x82 || image[i + 6] == 0x86) &&
                    (image[i + 7] == 0x94 || image[i + 7] == 0x96 || image[i + 7] == 0x98) &&
                    (image[i + 8] == 0x80 || image[i + 8] == 0x83) &&
                    (image[i + 9] == 0x20 || image[i + 9] == 0x26) &&
                    image[i + 10] == 0x39 &&
                    // 11-14: the checksum's address
                    (image[i + 15] == 0x2C || image[i + 15] == 0x2E) &&
                    (image[i + 16] == 0x00 || image[i + 16] == 0x03) &&
                    image[i + 17] == 0xE0 &&
                    (image[i + 18] == 0x8E || image[i + 18] == 0x8F) &&
                    image[i + 19] == 0xE0)
                {
                    sumAddress = ReadUInt32BE(image, (uint)i + 11);
                    // PCM Hammer takes the first match, and rejects one that points past the end.
                    return (long)sumAddress + 3 < image.Length;
                }
            }

            return false;
        }

        /// <summary>
        /// The whole-file sum, word by word, with the same skips and in the same order as PCM Hammer's loop, so that odd layouts (a sum next
        /// to a skipped area, say) come out the same as in the validator.
        /// </summary>
        private static uint Sum(byte[] image, uint sumAddress, bool skipParamBlock)
        {
            uint length = (uint)image.Length;
            bool osIdAt7FFF8 = length == Size512 && image[0x7FFFE] == 0xFF && image[0x7FFFF] == 0xFF;
            uint sum = 0;

            for (uint address = 0; address < length; address += 2)
            {
                if (address == sumAddress)
                {
                    address += 4;    // the sum itself
                }

                if (address == length - 6)
                {
                    address += 4;    // the OS id
                }

                if (length == Size512)
                {
                    if (address == 0x4000 && skipParamBlock)
                    {
                        address += 0x4000;    // the parameter block, 0x4000-0x7FFF
                    }

                    if (address == 0x7FFF8 && osIdAt7FFF8)
                    {
                        address += 4;    // some 1998 images keep the OS id here instead
                    }
                }
                else if (length == Size1024 && address == 0x4000)
                {
                    address += 0xC000;    // P05: 0x4000-0xFFFF is left out
                }

                if (address + 1 >= length)
                {
                    break;    // a skip ran off the end (PCM Hammer would fail here, and the file is invalid either way)
                }

                unchecked { sum += (uint)((image[address] << 8) | image[address + 1]); }
            }

            return sum;
        }

        /// <summary>PCM Hammer's parameter-block test: in a 1998 and later 512 KiB image one 8 KiB half of 0x4000-0x7FFF is erased.</summary>
        private static bool HasParamBlock(byte[] image) => IsErased(image, 0x4000, 0x2000) || IsErased(image, 0x6000, 0x2000);

        private static bool IsErased(byte[] image, int start, int length)
        {
            for (int i = start; i < start + length; i++)
            {
                if (image[i] != 0xFF)
                {
                    return false;
                }
            }

            return true;
        }

        private static uint ReadUInt32BE(byte[] image, uint at) =>
            (uint)((image[at] << 24) | (image[at + 1] << 16) | (image[at + 2] << 8) | image[at + 3]);

        private static void WriteUInt32BE(byte[] image, uint at, uint value)
        {
            image[at] = (byte)(value >> 24);
            image[at + 1] = (byte)(value >> 16);
            image[at + 2] = (byte)(value >> 8);
            image[at + 3] = (byte)value;
        }
    }
}
