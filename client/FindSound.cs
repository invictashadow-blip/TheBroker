using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BepInEx.Logging;

namespace RedValuables.Client;

/// <summary>Plays red_found.wav through Windows. The file can be swapped for any other 16-bit PCM wav.</summary>
internal sealed class FindSound(string path, ManualLogSource log)
{
    private const uint Async = 0x1;
    private const uint NoDefault = 0x2;
    private const uint Memory = 0x4;

    /// <summary>Level at 100 on the slider. The untouched file is far too loud next to the game.</summary>
    private const double MaxGain = 0.25;

    private readonly Lock _lock = new();
    private readonly byte[] _original = File.ReadAllBytes(path);
    private byte[]? _playing;
    private int _volume = -1;

    public void Play(int volume)
    {
        // Opening the sound device can take a moment, so keep that off the game's main thread
        Task.Run(() =>
        {
            try
            {
                lock (_lock)
                {
                    if (volume != _volume)
                    {
                        // Windows reads the buffer while it plays, so stop before letting go of the old one
                        PlaySound(null, 0, 0);
                        _playing = Scale(_original, volume);
                        _volume = volume;
                    }

                    if (!PlaySound(_playing, 0, Async | NoDefault | Memory))
                    {
                        log.LogWarning("Windows could not play red_found.wav. It has to be a 16-bit PCM wav file.");
                    }
                }
            }
            catch (Exception ex)
            {
                log.LogError(ex);
            }
        });
    }

    /// <summary>Copies the wav with its samples made quieter. The copy is pinned, because Windows keeps a pointer to it.</summary>
    internal static byte[] Scale(byte[] wav, int volume)
    {
        var copy = GC.AllocateUninitializedArray<byte>(wav.Length, pinned: true);
        wav.CopyTo(copy, 0);

        // Squared, because loudness is not heard in a straight line
        var gain = MaxGain * (volume / 100.0) * (volume / 100.0);
        var pos = 12;
        while (pos + 8 <= copy.Length)
        {
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(pos + 4)), (uint)(copy.Length - pos - 8));
            if (copy.AsSpan(pos, 4).SequenceEqual("data"u8))
            {
                foreach (ref var sample in MemoryMarshal.Cast<byte, short>(copy.AsSpan(pos + 8, size)))
                {
                    sample = (short)(sample * gain);
                }

                break;
            }

            pos += 8 + size + (size & 1);
        }

        return copy;
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(byte[]? sound, nint module, uint flags);
}
