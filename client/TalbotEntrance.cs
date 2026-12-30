using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.AnimationSequencePlayer;
using EFT.UI;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The last fight of the chapter: shortly after the raid on The Lab has started, the lights go out and Talbot speaks over the
/// announcer's speakers. The game has all of it in the normal map already. The lamp groups are the ones it switches itself in the dark
/// version of The Lab, and the speakers and subtitles are the ones of its own announcements there.
/// </summary>
internal static class TalbotEntrance
{
    // Enough to look around once with the lights on, and then to understand that they are gone. In seconds
    private const float LightsOut = 5;
    private const float Speaks = 3.5f;
    // The speakers leave this much between two recordings
    private const float Gap = 0.1f;
    // Every recording ends with the echo of the hall
    private const float Echo = 1;
    // Tried in game: 1.3 and 0.85 were too loud
    private const float Loudness = 0.45f;
    private const string Text = "TheBroker talbot speaker ";
    private const string Main = "LightGroup";
    /// <summary>What little light is left in the dark version. Off in the normal one.</summary>
    private const string Rest = "Dark_Area_Light";
    /// <summary>
    /// The lamps lose power three times and then go out one group after the other, in time with lights_out.wav (lights_out.py). The
    /// last to go are the things that glow by themselves.
    /// </summary>
    private static readonly (float At, string Group, bool On)[] Cuts =
    [
        (0, Main, false),
        (0.12f, Main, true),
        (0.55f, Main, false),
        (0.66f, Main, true),
        (0.78f, Main, false),
        (0.90f, Main, true),
        (1.50f, Rest, true),
        (1.50f, Main, false),
        (1.50f, "Inverted_Shadow_Light_zones", false),
        (1.95f, "General_Scenes_Embient_Lights", false),
        (2.35f, "Emissive", false),
    ];

    private enum Step
    {
        None,
        Waits,
        Dying,
        Dark,
        Speaking,
    }

    private static readonly List<AudioClip> Clips = [];
    private static readonly List<(AudioSource Source, float Volume)> Speakers = [];
    private static Menu _menu = null!;
    private static ManualLogSource _log = null!;
    private static string _folder = "";
    private static Step _step;
    private static float _next;
    private static float _until;
    private static QueuePlayer? _hall;
    private static readonly Dictionary<string, ControlledLampGroup> Groups = [];
    private static float _began;
    private static int _cut;
    private static AudioSource? _switch;

    public static void Enable(string voices, Menu menu, ManualLogSource log)
    {
        _folder = voices;
        _menu = menu;
        _log = log;
    }

    /// <summary>From the start of the raid until he has said all of it.</summary>
    public static bool IsPlaying => _step != Step.None;

    /// <summary>The fight with him in the story, for the whole raid.</summary>
    public static bool IsLastFight { get; private set; }

    /// <summary>The server says so for the raid of the last fight only.</summary>
    public static void Expect()
    {
        IsLastFight = true;
        _step = Step.Waits;
        _next = 0;
        _log.LogInfo("Talbot waits for the player on this map");
    }

    /// <summary>A new raid. The lamps and speakers of the last one are gone with its map.</summary>
    public static void Clear()
    {
        IsLastFight = false;
        _step = Step.None;
        _next = 0;
        _hall = null;
        Speakers.Clear();
        Groups.Clear();
        if (_switch != null)
        {
            UnityEngine.Object.Destroy(_switch.gameObject);
            _switch = null;
        }

        foreach (var clip in Clips)
        {
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        Clips.Clear();
    }

    /// <summary>Every frame, but there is only something to do in the first minute of that one raid.</summary>
    public static void Tick()
    {
        if (_step == Step.None || Time.time < _next)
        {
            return;
        }

        try
        {
            var player = Singleton<GameWorld>.Instance?.MainPlayer;
            if (player is null || Singleton<IBotGame>.Instance is not { Status: GameStatus.Started })
            {
                return;
            }

            if (_next == 0)
            {
                _next = Time.time + LightsOut;
                return;
            }

            if (!player.HealthController.IsAlive)
            {
                End(true);
                return;
            }

            switch (_step)
            {
                case Step.Waits:
                    _step = Step.Dying;
                    FindLamps();
                    PlaySwitch();
                    // Looking for the lamps takes a moment, so only now
                    _began = Time.time;
                    _cut = 0;
                    break;
                case Step.Dying:
                    TurnOff();
                    break;
                case Step.Dark:
                    _step = Step.Speaking;
                    Speak();
                    break;
                default:
                    if (Time.time >= _until)
                    {
                        End(false);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            // The lights and the voice do not need each other
            if (_step == Step.Dying)
            {
                _step = Step.Dark;
                _next = Time.time + Speaks;
            }
            else
            {
                _step = Step.None;
            }

            _log.LogError($"Talbot's entrance went wrong: {ex}");
        }
    }

    // Not the generic version of the search: the game only has those for the types it looks for itself
    internal static List<T> All<T>()
        where T : UnityEngine.Object
    {
        var found = new List<T>();
        foreach (var one in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<T>(), FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (one?.TryCast<T>() is { } right)
            {
                found.Add(right);
            }
        }

        return found;
    }

    private static void FindLamps()
    {
        Groups.Clear();
        var all = All<ControlledLampGroup>();
        foreach (var group in all)
        {
            Groups[group.gameObject.name] = group;
        }

        var missing = Cuts.Select(cut => cut.Group).Distinct().Where(name => !Groups.ContainsKey(name)).ToList();
        _log.LogInfo($"The lights of The Lab go out, {all.Count} groups on the map, missing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
    }

    private static void TurnOff()
    {
        // After a stutter only the last state of each group matters
        var now = new Dictionary<string, bool>();
        while (_cut < Cuts.Length && Time.time - _began >= Cuts[_cut].At)
        {
            now[Cuts[_cut].Group] = Cuts[_cut].On;
            _cut++;
        }

        foreach (var (name, on) in now)
        {
            if (Groups.TryGetValue(name, out var group) && group != null)
            {
                group.SetLightStateExternal(on);
            }
        }

        if (_cut == Cuts.Length)
        {
            _step = Step.Dark;
            _next = Time.time + Speaks;
        }
    }

    /// <summary>
    /// The sounds the game itself has for this: the one for the lights in the dark version of The Lab and that of a light switch there.
    /// Both are read from the player's own game, nothing of it comes with the mod. If the files are not as expected it is lights_out.wav.
    /// </summary>
    private static (float[] Samples, int Rate, int Channels) Blackout()
    {
        const int rate = 44100;
        try
        {
            var game = Path.Combine(BepInEx.Paths.GameRootPath, "EscapeFromTarkov_Data");
            var power = GameSound(Path.Combine(game, "sharedassets712.resource"), 13337632, 1266176);
            var lamp = GameSound(Path.Combine(game, "sharedassets516.resource"), 4099776, 176544);
            var mix = new float[(int)(1.5f * rate) * 2 + power.Length];
            Add(lamp, 0, 0.5f, 0.45f);
            Add(lamp, 0.55f, 0.4f, 0.22f);
            Add(lamp, 0.78f, 0.55f, 0.5f);
            Add(power, 1.5f, 2, 100);
            Add(lamp, 1.95f, 0.8f, 100);
            Add(lamp, 2.35f, 0.65f, 100);
            _log.LogInfo("The lights go out with the game's own sound");
            return (mix, rate, 2);

            void Add(float[] sound, float at, float gain, float length)
            {
                var start = (int)(at * rate) * 2;
                var count = Math.Min(Math.Min(sound.Length, mix.Length - start), (int)Math.Min(length * rate * 2, int.MaxValue / 2));
                // Cut short without a click
                var fade = rate / 5f;
                for (var i = 0; i < count; i++)
                {
                    mix[start + i] = Math.Clamp(mix[start + i] + sound[i] * gain * Math.Min(1, (count - i) / fade), -1, 1);
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning($"The game's own sound for the lights is not where it should be: {ex.Message}");
            return CallVoice.Read(File.ReadAllBytes(Path.Combine(_folder, "lights_out.wav")), 1);
        }
    }

    /// <summary>One uncompressed stereo sound out of the game's files. It has a header of 60 bytes and more that says how it is stored.</summary>
    private static float[] GameSound(string file, long at, int size)
    {
        var data = new byte[size];
        using (var stream = File.OpenRead(file))
        {
            stream.Seek(at, SeekOrigin.Begin);
            stream.ReadExactly(data);
        }

        var length = BitConverter.ToInt32(data, 20);
        var start = 60 + BitConverter.ToInt32(data, 12) + BitConverter.ToInt32(data, 16);
        if (!data.AsSpan(0, 4).SequenceEqual("FSB5"u8) || BitConverter.ToInt32(data, 24) != 2 || start + length != size)
        {
            throw new InvalidDataException($"{Path.GetFileName(file)} is different in this version of the game");
        }

        var samples = new float[length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(data, start + i * 2) / 32768f;
        }

        return samples;
    }

    /// <summary>Heard everywhere. The game's own volume for announcements applies.</summary>
    private static void PlaySwitch()
    {
        try
        {
            var (samples, rate, channels) = Blackout();
            var clip = AudioClip.Create("lights_out", samples.Length / channels, channels, rate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(samples, 0);
            Clips.Add(clip);
            _switch = new GameObject("TheBrokerLightsOut").AddComponent<AudioSource>();
            _switch.spatialBlend = 0;
            _switch.volume = 0.6f;
            foreach (var hall in All<QueuePlayer>())
            {
                if (hall.gameObject.name == "Announcer" && hall.GetComponentInChildren<AudioSource>(true) is { } speaker)
                {
                    _switch.outputAudioMixerGroup = speaker.outputAudioMixerGroup;
                }
            }

            _switch.clip = clip;
            _switch.Play();
        }
        catch (Exception ex)
        {
            _log.LogError($"The lights go out without a sound: {ex}");
        }
    }

    private static void Speak()
    {
        var files = new List<string>();
        while (Path.Combine(_folder, $"talbot_speaker_{files.Count + 1}.wav") is var file && File.Exists(file))
        {
            files.Add(file);
        }

        var speaks = _menu.HunterVoiceOn.Value && _menu.HunterVoiceVolume.Value > 0;
        var hall = _hall = speaks ? FindSpeakers() : null;
        var lines = new List<SubtitleParams>();
        var time = 0f;
        for (var i = 0; i < files.Count; i++)
        {
            var (samples, rate, channels) = CallVoice.Read(File.ReadAllBytes(files[i]), Loudness * Mathf.Min(CallVoice.Gain(_menu.HunterVoiceVolume.Value), 1));
            var length = (float)samples.Length / channels / rate;
            if (hall != null)
            {
                var clip = AudioClip.Create($"talbot_speaker_{i + 1}", samples.Length / channels, channels, rate, false);
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(samples, 0);
                Clips.Add(clip);
                hall.Play(clip);
            }

            lines.Add(new SubtitleParams { Key = Text + (i + 1), Start = time, End = time + length - Echo * 0.5f });
            time += length + Gap;
        }

        _until = Time.time + time;
        // Without a voice there is still something to read
        var screen = ItemUiContext.Instance?.SubtitlesController;
        if (screen != null && lines.Count > 0)
        {
            var data = new Il2CppReferenceArray<SubtitleParams>(lines.ToArray());
            screen.StartSubtitles(ESubtitlesSource.Common, data.Cast<Il2CppSystem.Collections.Generic.IEnumerable<SubtitleParams>>(), null);
        }

        _log.LogInfo($"Talbot speaks to the whole of The Lab: {files.Count} lines, {time:0} s, {Speakers.Count} speakers, subtitles {screen != null}");
    }

    /// <summary>The announcer's speakers, turned up while he talks. Some places to start in are far away from the nearest one.</summary>
    private static QueuePlayer? FindSpeakers()
    {
        foreach (var hall in All<QueuePlayer>())
        {
            if (hall.gameObject.name != "Announcer")
            {
                continue;
            }

            foreach (var source in hall.GetComponentsInChildren<AudioSource>(true))
            {
                Speakers.Add((source, source.volume));
                source.volume = 1;
            }

            return hall;
        }

        _log.LogWarning("The Lab has no announcer, so Talbot can only be read");
        return null;
    }

    private static void End(bool died)
    {
        _step = Step.None;
        if (died && _hall != null)
        {
            // The lines that are still to come
            _hall._queue?.Clear();
        }

        _hall = null;
        foreach (var (source, volume) in Speakers)
        {
            if (source != null)
            {
                source.volume = volume;
                if (died)
                {
                    source.Stop();
                }
            }
        }

        Speakers.Clear();
        if (died)
        {
            ItemUiContext.Instance?.SubtitlesController?.StopSubtitles(ESubtitlesSource.Common);
        }
    }
}
