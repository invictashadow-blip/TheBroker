using BepInEx.Logging;
using Comfort.Common;
using EFT;
using SPTushonka.Common.Http;
using UnityEngine;

namespace RedValuables.Client;

/// <summary>
/// The Broker gives his mask away in the last call, so from then on he shows his face wherever the game shows his picture. The game keeps
/// one picture for each trader and only fetches it if it has none, so ours is put in that place. The server is asked on every start and
/// after each call, nothing is saved.
/// </summary>
internal static class Portrait
{
    private static ManualLogSource _log = null!;
    private static string _file = "";
    private static Sprite? _face;
    /// <summary>The chapter is finished for the player who is logged in.</summary>
    private static volatile bool _finished;
    private static volatile bool _asking;
    private static float _next;
    /// <summary>When to ask the server. The end of a call takes it a moment.</summary>
    private static readonly Queue<float> Questions = new();
    private static bool _broken;

    public static void Enable(string folder, ManualLogSource log)
    {
        _file = Path.Combine(folder, "broker_unmasked.png");
        _log = log;
    }

    /// <summary>The server's answer, when somebody else has asked already.</summary>
    public static void Finished(bool finished) => _finished = finished;

    public static void AfterCall()
    {
        if (_finished)
        {
            return;
        }

        Questions.Clear();
        foreach (var seconds in new[] { 1, 4, 12 })
        {
            Questions.Enqueue(Time.unscaledTime + seconds);
        }
    }

    public static void Tick()
    {
        if (_broken || _file == "" || Time.unscaledTime < _next)
        {
            return;
        }

        _next = Time.unscaledTime + 1;
        try
        {
            if (Questions.Count > 0 && Time.unscaledTime >= Questions.Peek())
            {
                Questions.Dequeue();
                Ask();
            }

            if (_finished)
            {
                Show();
            }
        }
        catch (Exception ex)
        {
            _broken = true;
            _log.LogError($"The Broker keeps his mask on in his picture: {ex}");
        }
    }

    private static void Show()
    {
        if (!TarkovApplication.Exist(out var app) || app.Session?.Profile?.TradersInfo is not { } traders
            || !traders.TryGetValue(new MongoID(CallPatches.BrokerId), out var trader) || trader?.Settings is not { } settings)
        {
            return;
        }

        if (_face == null)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(_file)))
            {
                throw new InvalidDataException($"{_file} is not a picture");
            }

            _face = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            _face.hideFlags = HideFlags.HideAndDontSave;
        }

        if (settings._avatar == _face)
        {
            return;
        }

        settings._avatar = _face;
        _log.LogInfo("The Broker shows his face");
    }

    private static void Ask()
    {
        if (_asking)
        {
            return;
        }

        _asking = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Il2CppInterop.Runtime.IL2CPP.il2cpp_thread_attach(Il2CppInterop.Runtime.IL2CPP.il2cpp_domain_get());
                _finished |= int.TryParse(RequestHandler.PostJson("/redvaluables/finished", "{}").Trim(), out var state) && state > 0;
            }
            catch (Exception ex)
            {
                _log.LogWarning($"Could not ask for The Broker's picture: {ex.Message}");
            }
            finally
            {
                _asking = false;
            }
        });
    }
}
