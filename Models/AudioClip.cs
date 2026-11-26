using System.IO;

namespace FtxDigitalConsole.Models;

public sealed class AudioClip
{
    public AudioClip(string path)
    {
        Path = path;
        Created = File.GetCreationTime(path);
        double seconds = new FileInfo(path).Length / 96000.0; // 48 kHz, 16-bit, mono
        Duration = TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss");
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public DateTime Created { get; }
    public string Duration { get; }
}
