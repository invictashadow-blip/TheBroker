using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The Broker's recorded lines, one 16-bit wav per line in the voice folder. They play through the laptop's own speaker,
/// so the game's volume settings apply and the game itself silences him when a line is skipped or the laptop is closed.
/// </summary>
internal sealed class CallVoice(string folder, Menu menu, ManualLogSource log)
{
    /// <summary>Level at 100 on the slider. At the default the recording plays as it is.</summary>
    private const float MaxGain = 1.4f;

    private AudioClip? _clip;
    private AudioSource? _speaker;
    private float _blend;

    public void Say(string line, AudioSource speaker)
    {
        // The line is a file name that comes from the server, so only plain names are looked up
        if (!menu.VoiceOn.Value || !line.StartsWith("broker_") || line.Any(c => c != '_' && !char.IsAsciiLetterOrDigit(c)))
        {
            return;
        }

        var file = Path.Combine(folder, line + ".wav");
        if (!File.Exists(file))
        {
            log.LogWarning($"The Broker has no recording for {line}");
            return;
        }

        var (samples, rate, channels) = Read(File.ReadAllBytes(file), Gain(menu.VoiceVolume.Value));
        var old = _clip;
        _clip = AudioClip.Create(line, samples.Length / channels, channels, rate, false);
        _clip.hideFlags = HideFlags.HideAndDontSave;
        _clip.SetData(samples, 0);
        if (_speaker == null)
        {
            // The room around the laptop is in the recording, a bit different for each ear. Placed in 3D the game would mix both ears into one
            _speaker = speaker;
            _blend = speaker.spatialBlend;
            speaker.spatialBlend = 0;
        }

        speaker.clip = _clip;
        speaker.Play();
        log.LogInfo($"The Broker says {line}, {(float)samples.Length / channels / rate:0.0} s, playing {speaker.isPlaying}, speaker volume {speaker.volume:0.00}, was placed {_blend:0.00}");

        if (old != null)
        {
            UnityEngine.Object.Destroy(old);
        }
    }

    /// <summary>Hands the speaker back the way it was.</summary>
    public void End()
    {
        if (_speaker != null)
        {
            _speaker.spatialBlend = _blend;
        }

        _speaker = null;
    }

    /// <summary>Squared, because loudness is not heard in a straight line.</summary>
    internal static float Gain(int volume) => MaxGain * (volume / 100f) * (volume / 100f);

    internal static (float[] Samples, int Rate, int Channels) Read(byte[] wav, float gain)
    {
        var rate = 0;
        var channels = 1;
        var pos = 12;
        while (pos + 8 <= wav.Length)
        {
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(pos + 4)), (uint)(wav.Length - pos - 8));
            var name = wav.AsSpan(pos, 4);
            var body = wav.AsSpan(pos + 8, size);
            if (name.SequenceEqual("fmt "u8))
            {
                if (BinaryPrimitives.ReadInt16LittleEndian(body) != 1 || BinaryPrimitives.ReadInt16LittleEndian(body[14..]) != 16)
                {
                    throw new InvalidDataException("The recording has to be a 16-bit PCM wav file");
                }

                channels = BinaryPrimitives.ReadInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
            }
            else if (name.SequenceEqual("data"u8))
            {
                var pcm = MemoryMarshal.Cast<byte, short>(body);
                var samples = new float[pcm.Length];
                for (var i = 0; i < pcm.Length; i++)
                {
                    samples[i] = Math.Clamp(pcm[i] / 32768f * gain, -1f, 1f);
                }

                return (samples, rate, channels);
            }

            pos += 8 + size + (size & 1);
        }

        throw new InvalidDataException("The recording has no sound in it");
    }
}
