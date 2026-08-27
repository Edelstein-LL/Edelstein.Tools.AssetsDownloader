using Edelstein.Assets.Usm;

using Spectre.Console;

using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

namespace Edelstein.Tools.AssetDownloader;

public class MediaDecryptor
{
    private readonly UsmDemuxer _usmDemuxer = new(0x46537c6ceb39d400);

    private static readonly JsonSerializerOptions S2AwJsonOptions =
        new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed record S2AwHeader(string Sheet, S2AwCue[] Cues);

    private sealed record S2AwCue(string Cue, string Md5, long Offset, long Length);

    public async Task<int> DecryptAsync(DirectoryInfo inputDir, DirectoryInfo outputDir)
    {
        outputDir.Create();

        List<string> classicSoundsFilePaths = [];
        List<string> modernSoundsFilePaths = [];

        foreach (string filePath in Directory.EnumerateFiles(inputDir.FullName, "*.awb", SearchOption.AllDirectories))
        {
            if (await IsS2AwContainerAsync(filePath))
                modernSoundsFilePaths.Add(filePath);
            else
                classicSoundsFilePaths.Add(filePath);
        }

        classicSoundsFilePaths.AddRange(Directory.EnumerateFiles(inputDir.FullName, "*.acb", SearchOption.AllDirectories));

        List<string> classicMovieFilePaths = Directory.EnumerateFiles(inputDir.FullName, "*.usm", SearchOption.AllDirectories).ToList();
        List<string> modernMovieFilePaths = Directory.EnumerateFiles(inputDir.FullName, "*.mp4", SearchOption.AllDirectories).ToList();

        if (classicSoundsFilePaths.Count > 0 && !await IsVgmstreamAvailable())
        {
            AnsiConsole.MarkupLine("vgmstream-cli has not been found! " +
                "Have you downloaded it and extracted to program's location? " +
                "Download vgmstream-cli: [link]https://github.com/vgmstream/vgmstream/releases/latest[/]");
            return 1;
        }

        if (classicMovieFilePaths.Count > 0 && !await IsFFmpegAvailable())
        {
            AnsiConsole.MarkupLine("ffmpeg has not been found! " +
                "Have you installed it? " +
                "Download ffmpeg: [link]https://ffmpeg.org/download.html[/]");
            return 1;
        }

        AnsiConsole.Write("Starting decryption...");

        int totalSounds = classicSoundsFilePaths.Count + modernSoundsFilePaths.Count;

        await AnsiConsole.Progress()
            .HideCompleted(true)
            .AutoClear(true)
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
            .StartAsync(async progressContext =>
            {
                ProgressTask globalTask = progressContext.AddTask($"Sounds progress (0/{totalSounds})", true, totalSounds);

                foreach (string filePath in classicSoundsFilePaths)
                {
                    string relativePath = Path.GetRelativePath(inputDir.FullName, filePath);
                    string fileOutputDir = Path.Combine(outputDir.FullName, Path.GetDirectoryName(relativePath)!,
                        Path.GetFileNameWithoutExtension(filePath));
                    Directory.CreateDirectory(fileOutputDir);

                    await DecryptSoundsFile(filePath, fileOutputDir);

                    globalTask.Increment(1);
                    globalTask.Description = $"Sounds progress ({(int)globalTask.Value}/{totalSounds})";
                }

                foreach (string filePath in modernSoundsFilePaths)
                {
                    string relativePath = Path.GetRelativePath(inputDir.FullName, filePath);
                    string fileOutputDir = Path.Combine(outputDir.FullName, Path.GetDirectoryName(relativePath)!,
                        Path.GetFileNameWithoutExtension(filePath));
                    Directory.CreateDirectory(fileOutputDir);

                    await ExtractS2AwContainerAsync(filePath, fileOutputDir);

                    globalTask.Increment(1);
                    globalTask.Description = $"Sounds progress ({(int)globalTask.Value}/{totalSounds})";
                }

                globalTask.StopTask();
            });

        int totalMovies = classicMovieFilePaths.Count + modernMovieFilePaths.Count;

        await AnsiConsole.Progress()
            .HideCompleted(true)
            .AutoClear(true)
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
            .StartAsync(async progressContext =>
            {
                ProgressTask globalTask = progressContext.AddTask($"Movies progress (0/{totalMovies})", true, totalMovies);

                foreach (string filePath in classicMovieFilePaths)
                {
                    string relativePath = Path.GetRelativePath(inputDir.FullName, filePath);
                    string fileOutputDir = Path.Combine(outputDir.FullName, Path.GetDirectoryName(relativePath)!,
                        Path.GetFileNameWithoutExtension(filePath));
                    Directory.CreateDirectory(fileOutputDir);

                    await DecryptMovie(filePath, fileOutputDir);

                    globalTask.Increment(1);
                    globalTask.Description = $"Movies progress ({(int)globalTask.Value}/{totalMovies})";
                }

                foreach (string filePath in modernMovieFilePaths)
                {
                    string relativePath = Path.GetRelativePath(inputDir.FullName, filePath);
                    string fileOutputDir = Path.Combine(outputDir.FullName, Path.GetDirectoryName(relativePath)!,
                        Path.GetFileNameWithoutExtension(filePath));
                    Directory.CreateDirectory(fileOutputDir);

                    File.Copy(filePath, Path.Combine(fileOutputDir, Path.GetFileName(filePath)), true);

                    globalTask.Increment(1);
                    globalTask.Description = $"Movies progress ({(int)globalTask.Value}/{totalMovies})";
                }

                globalTask.StopTask();
            });

        AnsiConsole.WriteLine("Success!");
        AnsiConsole.WriteLine("Press any key to exit...");
        Console.ReadKey();

        return 0;
    }

    private static async Task<bool> IsVgmstreamAvailable()
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "vgmstream-cli",
                Arguments = "-h",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            Process process = Process.Start(psi)!;

            await process.StandardOutput.ReadToEndAsync();
            await process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            return process.ExitCode == 1;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> IsFFmpegAvailable()
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "ffmpeg",
                Arguments = "-version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            Process process = Process.Start(psi)!;

            await process.StandardOutput.ReadToEndAsync();
            await process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> IsS2AwContainerAsync(string filePath)
    {
        await using FileStream fs = File.OpenRead(filePath);
        if (fs.Length < 4)
            return false;

        byte[] magic = new byte[4];
        await fs.ReadExactlyAsync(magic.AsMemory(0, 4));
        return magic[0] == (byte)'S' && magic[1] == (byte)'2' && magic[2] == (byte)'A' && magic[3] == (byte)'W';
    }

    private static async Task ExtractS2AwContainerAsync(string inputFilePath, string outputDir)
    {
        await using FileStream fs = File.OpenRead(inputFilePath);

        byte[] fixedHeader = new byte[12];
        await fs.ReadExactlyAsync(fixedHeader.AsMemory(0, 12));
        int jsonLength = BinaryPrimitives.ReadInt32LittleEndian(fixedHeader.AsSpan(8, 4));

        byte[] jsonBytes = new byte[jsonLength];
        await fs.ReadExactlyAsync(jsonBytes.AsMemory(0, jsonLength));

        S2AwHeader header = JsonSerializer.Deserialize<S2AwHeader>(jsonBytes, S2AwJsonOptions)
            ?? throw new InvalidDataException("Empty S2AW JSON header");

        long payloadStart = fs.Position;
        byte[] copyBuffer = ArrayPool<byte>.Shared.Rent(1 << 20);

        try
        {
            foreach (S2AwCue cue in header.Cues)
            {
                fs.Position = payloadStart + cue.Offset;

                await using FileStream cueStream = File.Open(Path.Combine(outputDir, $"{cue.Cue}.ogg"),
                    FileMode.Create, FileAccess.Write);

                long remaining = cue.Length;
                while (remaining > 0)
                {
                    int chunk = (int)Math.Min(copyBuffer.Length, remaining);
                    int read = await fs.ReadAsync(copyBuffer.AsMemory(0, chunk));
                    if (read <= 0)
                        throw new EndOfStreamException($"Truncated S2AW payload for cue {cue.Cue}");
                    await cueStream.WriteAsync(copyBuffer.AsMemory(0, read));
                    remaining -= read;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(copyBuffer);
        }
    }

    private static async Task DecryptSoundsFile(string inputFilePath, string outputDir)
    {
        ProcessStartInfo psi = new()
        {
            FileName = "vgmstream-cli",
            Arguments = $"-o \"{Path.Combine(outputDir, "?n.wav")}\" -S 0 \"{inputFilePath}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        Process process = Process.Start(psi)!;

        await process.StandardOutput.ReadToEndAsync();
        await process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            AnsiConsole.MarkupLine("[red]Something went wrong...[/]");
            throw new Exception();
        }
    }

    private async Task DecryptMovie(string inputFilePath, string outputDir)
    {
        DemuxResult demuxResult;

        await using (FileStream input = File.Open(inputFilePath, FileMode.Open, FileAccess.Read))
        {
            demuxResult = await _usmDemuxer.Demux(input, outputDir);
        }

        ProcessStartInfo psi = new()
        {
            FileName = "ffmpeg",
            Arguments =
                $"-i \"{demuxResult.VideoPaths[0]}\" -c:v copy {Path.Combine(outputDir, Path.GetFileNameWithoutExtension(inputFilePath) + ".mkv")}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        psi.Arguments = demuxResult.AudioPaths.Count > 0
            ? $"-i \"{demuxResult.VideoPaths[0]}\" -i \"{demuxResult.AudioPaths[0]}\" -c:v copy -c:a flac {Path.Combine(outputDir, Path.GetFileNameWithoutExtension(inputFilePath) + ".mkv")}"
            : $"-i \"{demuxResult.VideoPaths[0]}\" -c:v copy {Path.Combine(outputDir, Path.GetFileNameWithoutExtension(inputFilePath) + ".mkv")}";

        Process process = Process.Start(psi)!;

        await process.StandardOutput.ReadToEndAsync();
        await process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            AnsiConsole.MarkupLine("[red]Something went wrong...[/]");
            throw new Exception();
        }
    }
}
