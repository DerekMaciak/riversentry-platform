using NAudio.Wave;
using NAudio.Wave.SampleProviders;

var maxDuration = TimeSpan.FromSeconds(29);

if (args.Length == 0 || args.Length % 2 != 0)
{
    Console.Error.WriteLine("Usage: AudioConvert <input1.mp3> <output1.wav> [<input2.mp3> <output2.wav> ...]");
    return 1;
}

for (var i = 0; i < args.Length; i += 2)
{
    var inputPath = Path.GetFullPath(args[i]);
    var outputPath = Path.GetFullPath(args[i + 1]);

    if (!File.Exists(inputPath))
    {
        Console.Error.WriteLine($"Input not found: {inputPath}");
        return 1;
    }

    var outputDirectory = Path.GetDirectoryName(outputPath);
    if (string.IsNullOrWhiteSpace(outputDirectory))
    {
        Console.Error.WriteLine($"Invalid output path: {outputPath}");
        return 1;
    }

    Directory.CreateDirectory(outputDirectory);

    using var reader = new AudioFileReader(inputPath);
    var source = new OffsetSampleProvider(reader)
    {
        Take = reader.TotalTime > maxDuration ? maxDuration : reader.TotalTime
    };

    WaveFileWriter.CreateWaveFile16(outputPath, source);

    Console.WriteLine($"Converted {Path.GetFileName(inputPath)} ({reader.TotalTime}) -> {Path.GetFileName(outputPath)} ({source.Take})");
}

return 0;
