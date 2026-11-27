using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>Offline QR encoder for short room invitations (QR versions 1-4, error correction L).</summary>
public static class QRCodeV1
{
    private static int Size;
    private static int DataCodewords;
    private static int EccCodewords;

    public static Texture2D CreateTexture(string text, int pixelsPerModule = 8)
    {
        byte[] payload = Encoding.UTF8.GetBytes(text);
        int version = payload.Length <= 17 ? 1 : payload.Length <= 32 ? 2 : payload.Length <= 53 ? 3 : payload.Length <= 78 ? 4 : 0;
        if (version == 0) throw new ArgumentException("Room QR text must fit within 78 UTF-8 bytes.", nameof(text));
        Size = 17 + version * 4;
        DataCodewords = version == 1 ? 19 : version == 2 ? 34 : version == 3 ? 55 : 80;
        EccCodewords = version == 1 ? 7 : version == 2 ? 10 : version == 3 ? 15 : 20;

        var bits = new List<int>();
        AppendBits(bits, 0x4, 4); // byte mode
        AppendBits(bits, payload.Length, 8);
        foreach (byte value in payload) AppendBits(bits, value, 8);
        for (int i = 0; i < 4 && bits.Count < DataCodewords * 8; i++) bits.Add(0);
        while (bits.Count % 8 != 0) bits.Add(0);

        var data = new List<byte>(DataCodewords);
        for (int i = 0; i < bits.Count; i += 8)
        {
            int value = 0;
            for (int j = 0; j < 8; j++) value = (value << 1) | bits[i + j];
            data.Add((byte)value);
        }
        byte[] pad = { 0xEC, 0x11 };
        for (int i = 0; data.Count < DataCodewords; i++) data.Add(pad[i % 2]);

        byte[] codewords = new byte[DataCodewords + EccCodewords];
        data.CopyTo(codewords);
        byte[] ecc = ReedSolomon(data.ToArray(), EccCodewords);
        Array.Copy(ecc, 0, codewords, DataCodewords, EccCodewords);

        bool[,] modules = new bool[Size, Size];
        bool[,] function = new bool[Size, Size];
        DrawFinder(modules, function, 3, 3);
        DrawFinder(modules, function, Size - 4, 3);
        DrawFinder(modules, function, 3, Size - 4);
        for (int i = 8; i < Size - 8; i++)
        {
            SetFunction(modules, function, i, 6, i % 2 == 0);
            SetFunction(modules, function, 6, i, i % 2 == 0);
        }
        if (version > 1) DrawAlignment(modules, function, Size - 7, Size - 7);
        DrawFormat(modules, function);
        PlaceData(modules, function, codewords);
        DrawFormat(modules, function);

        const int quiet = 4;
        int textureSize = (Size + quiet * 2) * pixelsPerModule;
        var texture = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false);
        texture.name = "Room Invitation QR";
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[textureSize * textureSize];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
        for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
        {
            if (!modules[y, x]) continue;
            int left = (x + quiet) * pixelsPerModule;
            int bottom = (Size - 1 - y + quiet) * pixelsPerModule;
            for (int py = bottom; py < bottom + pixelsPerModule; py++)
                for (int px = left; px < left + pixelsPerModule; px++)
                    pixels[py * textureSize + px] = new Color32(0, 0, 0, 255);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    private static void AppendBits(List<int> output, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--) output.Add((value >> i) & 1);
    }

    private static byte[] ReedSolomon(byte[] data, int degree)
    {
        byte[] generator = { 1 };
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            var next = new byte[generator.Length + 1];
            for (int j = 0; j < generator.Length; j++)
            {
                next[j] ^= generator[j];
                next[j + 1] ^= Multiply(generator[j], root);
            }
            generator = next;
            root = Multiply(root, 2);
        }

        var remainder = new byte[degree];
        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ remainder[0]);
            for (int j = 0; j < degree - 1; j++)
                remainder[j] = (byte)(remainder[j + 1] ^ Multiply(generator[j + 1], factor));
            remainder[degree - 1] = Multiply(generator[degree], factor);
        }
        return remainder;
    }

    private static byte Multiply(byte x, byte y)
    {
        int result = 0;
        for (int i = 7; i >= 0; i--)
        {
            result = (result << 1) ^ (((result >> 7) & 1) * 0x11D);
            result ^= ((y >> i) & 1) * x;
        }
        return (byte)result;
    }

    private static void DrawFinder(bool[,] modules, bool[,] function, int centerX, int centerY)
    {
        for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
        {
            int x = centerX + dx, y = centerY + dy;
            if (x < 0 || x >= Size || y < 0 || y >= Size) continue;
            int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
            SetFunction(modules, function, x, y, distance <= 3 && distance != 2);
        }
    }

    private static void DrawAlignment(bool[,] modules, bool[,] function, int centerX, int centerY)
    {
        for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
        {
            int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
            SetFunction(modules, function, centerX + dx, centerY + dy, distance != 1);
        }
    }

    private static void DrawFormat(bool[,] modules, bool[,] function)
    {
        int value = 8 << 10; // Error correction L and mask 0
        int remainder = value;
        for (int i = 14; i >= 10; i--)
            if (((remainder >> i) & 1) != 0) remainder ^= 0x537 << (i - 10);
        int format = (value | remainder) ^ 0x5412;

        for (int i = 0; i <= 5; i++) SetFunction(modules, function, 8, i, Bit(format, i));
        SetFunction(modules, function, 8, 7, Bit(format, 6));
        SetFunction(modules, function, 8, 8, Bit(format, 7));
        SetFunction(modules, function, 7, 8, Bit(format, 8));
        for (int i = 9; i < 15; i++) SetFunction(modules, function, 14 - i, 8, Bit(format, i));
        for (int i = 0; i < 8; i++) SetFunction(modules, function, Size - 1 - i, 8, Bit(format, i));
        for (int i = 8; i < 15; i++) SetFunction(modules, function, 8, Size - 15 + i, Bit(format, i));
        SetFunction(modules, function, 8, Size - 8, true); // fixed dark module
    }

    private static bool Bit(int value, int index) => ((value >> index) & 1) != 0;

    private static void PlaceData(bool[,] modules, bool[,] function, byte[] codewords)
    {
        int bitIndex = 0;
        bool upward = true;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int step = 0; step < Size; step++)
            {
                int y = upward ? Size - 1 - step : step;
                for (int offset = 0; offset < 2; offset++)
                {
                    int x = right - offset;
                    if (function[y, x]) continue;
                    bool value = bitIndex < codewords.Length * 8 && Bit(codewords[bitIndex >> 3], 7 - (bitIndex & 7));
                    bitIndex++;
                    if ((x + y) % 2 == 0) value = !value; // mask 0
                    modules[y, x] = value;
                }
            }
            upward = !upward;
        }
    }

    private static void SetFunction(bool[,] modules, bool[,] function, int x, int y, bool value)
    {
        if (x < 0 || x >= Size || y < 0 || y >= Size) return;
        modules[y, x] = value;
        function[y, x] = true;
    }
}
