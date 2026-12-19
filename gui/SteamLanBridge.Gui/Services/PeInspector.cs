namespace SteamLanBridge.Gui;

public static class PeInspector
{
    public static GameBitness Inspect(string executablePath)
    {
        try
        {
            using FileStream stream = new(
                executablePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using BinaryReader reader = new(stream);

            if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return GameBitness.Unknown;
            stream.Position = 0x3C;
            int peOffset = reader.ReadInt32();
            if (peOffset < 0 || peOffset > stream.Length - 24) return GameBitness.Unknown;

            stream.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550) return GameBitness.Unknown; // "PE\0\0"
            ushort machine = reader.ReadUInt16();
            return machine switch
            {
                0x014C => GameBitness.X86,
                0x8664 => GameBitness.X64,
                0xAA64 => GameBitness.Arm64,
                _ => GameBitness.Unknown,
            };
        }
        catch (IOException)
        {
            return GameBitness.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return GameBitness.Unknown;
        }
    }
}
