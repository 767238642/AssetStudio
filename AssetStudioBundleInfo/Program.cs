using System;
using System.Text.Json;
using AssetStudio;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: AssetStudioBundleInfo <path> [--crc <uint>] [--offset <long>]");
    return 2;
}

var path = args[0];
uint crc = 0;
long offset = 0;

for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--crc" when i + 1 < args.Length:
            crc = uint.Parse(args[++i]);
            break;
        case "--offset" when i + 1 < args.Length:
            offset = long.Parse(args[++i]);
            break;
        default:
            Console.Error.WriteLine("Unknown or incomplete argument: " + args[i]);
            return 2;
    }
}

var result = AssetBundleInfoReader.ReadFromFileInternal(path, crc, offset);
Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions
{
    WriteIndented = true
}));

return 0;
