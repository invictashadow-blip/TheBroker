using BepInEx.Logging;
using ChatShared;
using EFT;
using EFT.Dialogs;
using EFT.Interactive;
using EFT.Quests;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Video;

namespace RedValuables.Client;

/// <summary>
/// The Broker calls over the laptop in the hideout, the way Mr. Kerman does. The game already runs the conversation for any trader,
/// but it only knows Kerman's face, so the picture is swapped here for as long as The Broker is on the line.
/// </summary>
internal static class CallPatches
{
    internal const string BrokerId = "ffd528d66af4583d83217487";
    /// <summary>The quests that are nothing but a call: First Contact and the ones after Cold Trail, Dead Drop and Old Colours.</summary>
    private static readonly string[] CallIds =
    [
        "73ffa22caa6fcb3cab6a4edf", "773dd203b960fcc450870050", "8c377ec4d9704a551723c903", "6703d9534b08d109d5db1e96", "dbe2295d478d12bad5038940",
        // Later calls, and the steps that wait for a call
        "f28c8e464ed02b60a777c3a0", "d8e68dc2c7037d4d672a431f", "73cf7c2b3e92f70b2e6cadd6", "ed3b5400817b0814ff9dfc44",
        "449ce6af22f8a9edcffd778c", "bd755826874c48da05f6d2ab", "b5ad86a9e89f108c3a5f4ef9", "59924cff548889b0d33e1408",
    ];
    private const string ActionKey = "Hideout/DialogueEntryPoint/TheBroker";

    private static ManualLogSource _log = null!;
    private static string _idleFile = "";
    private static string _talkFile = "";

    private static bool _typeKnown;
    private static string? _kermanAction;
    /// <summary>His invitation is waiting, so the laptop shows him before anyone sits down.</summary>
    private static bool _waiting;
    /// <summary>Stays on until the conversation is over, because the invitation is gone as soon as the quest is accepted.</summary>
    private static bool _inCall;
    public static bool InCall => _inCall;

    /// <summary>He has just hung up. The game would show Mr. Kerman again, so the screen stays black until somebody else is on the line or the hideout is left.</summary>
    private static bool _hungUp;
    private static bool _failed;

    private static CallVoice _voice = null!;
    /// <summary>The line the game is about to play. Its sound starts when he starts to talk, after the picture has flickered.</summary>
    private static string? _line;

    private static DialogueVideoAnimationPlayer? _laptop;
    private static VideoPlayer? _idle;
    private static VideoPlayer? _talk;
    private static RenderTexture? _idlePicture;
    private static RenderTexture? _talkPicture;
    private static RenderTexture? _parking;
    private static float _startedAt;
    private static bool _reported;

    private static bool _taken;
    private static RenderTexture? _gameScreen;
    private static Texture? _gameImage;
    private static Rect _gameCrop;
    /// <summary>The laptop shows its picture through the image, so ours can go straight in there.</summary>
    private static bool _useImage;

    public static void Enable(string folder, Menu menu, ManualLogSource log)
    {
        _log = log;
        _voice = new CallVoice(Path.Combine(folder, "voice"), menu, log);
        _idleFile = Path.Combine(folder, "broker_idle.webm");
        _talkFile = Path.Combine(folder, "broker_talk.webm");

        var harmony = new Harmony("com.invicta.thebroker.calls");
        harmony.Patch(
            AccessTools.Method(typeof(HideoutDialogEntryPoint), nameof(HideoutDialogEntryPoint.UpdateAvailability)),
            postfix: new HarmonyMethod(typeof(CallPatches), nameof(AfterUpdate))
        );
        harmony.Patch(
            AccessTools.Method(typeof(HideoutDialogEntryPoint), nameof(HideoutDialogEntryPoint.StartDialogue), [typeof(HideoutPlayerOwner), typeof(bool)]),
            prefix: new HarmonyMethod(typeof(CallPatches), nameof(BeforeStart))
        );
        harmony.Patch(
            AccessTools.Method(typeof(DialogLaptopPresenter), nameof(DialogLaptopPresenter.ShowPreview)),
            postfix: new HarmonyMethod(typeof(CallPatches), nameof(AfterShow))
        );
        harmony.Patch(
            AccessTools.Method(typeof(DialogLaptopPresenter), nameof(DialogLaptopPresenter.Show)),
            postfix: new HarmonyMethod(typeof(CallPatches), nameof(AfterShow))
        );
        harmony.Patch(
            AccessTools.Method(typeof(ClientDialogController), nameof(ClientDialogController.StopDialog)),
            postfix: new HarmonyMethod(typeof(CallPatches), nameof(AfterStop))
        );
        harmony.Patch(
            AccessTools.Method(typeof(DialogueVideoAnimationPlayer), nameof(DialogueVideoAnimationPlayer.Play), [typeof(string), typeof(float)]),
            prefix: new HarmonyMethod(typeof(CallPatches), nameof(BeforeLine))
        );
    }

    /// <summary>These quests are only the call itself. An "Objective complete" right after it would say nothing new, and for the first one it would show up before the chapter does.</summary>
    public static void HidePopup()
    {
        var harmony = new Harmony("com.invicta.thebroker.popup");
        var prefix = new HarmonyMethod(typeof(CallPatches), nameof(BeforePopup));
        harmony.Patch(AccessTools.Method(typeof(QuestNotificationManager), nameof(QuestNotificationManager.NotifyConditionalStatusChanged)), prefix: prefix);
        harmony.Patch(AccessTools.Method(typeof(QuestNotificationManager), nameof(QuestNotificationManager.NotifyConditionChanged)), prefix: prefix);
    }

    private static bool BeforePopup(Quest __0)
    {
        try
        {
            return __0 is null || !CallIds.Contains(__0.Id.ToString());
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
            return true;
        }
    }

    /// <summary>The game looks up what kind of trader is calling and stops with an error for one it does not know.</summary>
    public static void AddTraderType()
    {
        if (_typeKnown)
        {
            return;
        }

        try
        {
            var types = Profile.TraderInfo.TraderIdToType.Cast<Il2CppSystem.Collections.Generic.Dictionary<MongoID, Profile.ETraderType>>();
            var id = new MongoID(BrokerId);
            if (!types.ContainsKey(id))
            {
                types.Add(id, Profile.ETraderType.MrKerman);
            }

            _typeKnown = types.ContainsKey(id);
            _log.LogInfo($"The Broker can call the hideout laptop: {_typeKnown}");
        }
        catch (Exception ex)
        {
            _log.LogError($"The Broker cannot call the hideout laptop: {ex}");
        }
    }

    private static void AfterUpdate(HideoutDialogEntryPoint __instance)
    {
        try
        {
            // The radio is the same kind of object and stays as it is
            if (__instance._dialogMediaPresenter?.TryCast<DialogLaptopPresenter>() is not { } presenter)
            {
                return;
            }

            _waiting = __instance._isEnabled && __instance._traderId == BrokerId;
            _kermanAction ??= __instance._actionNameLocaleKey;
            __instance._actionNameLocaleKey = _waiting ? ActionKey : _kermanAction;
            if (__instance._isEnabled && !_waiting && DialogInvitationMessagesStorage.Instance.TraderHasMessageData(__instance._traderId))
            {
                // Somebody else is calling
                _hungUp = false;
            }

            if (_waiting)
            {
                AddTraderType();
                _laptop = presenter._videoAnimationPlayer;
                _log.LogInfo("The Broker is waiting on the hideout laptop");
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void BeforeStart(HideoutDialogEntryPoint __instance)
    {
        try
        {
            AddTraderType();
            _inCall = __instance._traderId == BrokerId;
            _hungUp = false;
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void AfterShow(DialogLaptopPresenter __instance)
    {
        try
        {
            _laptop = __instance._videoAnimationPlayer;
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void AfterStop()
    {
        if (_inCall)
        {
            Portrait.AfterCall();
        }

        _hungUp |= _inCall;
        _inCall = false;
        _line = null;
        try
        {
            _voice.End();
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    private static void BeforeLine(string __0) => _line = _inCall ? __0 : null;

    private static void Speak()
    {
        if (_line == null || !IsTalking())
        {
            return;
        }

        var line = _line;
        _line = null;
        try
        {
            _voice.Say(line, _laptop!._audioSource);
        }
        catch (Exception ex)
        {
            _log.LogError($"The Broker stays silent, his subtitles still show: {ex}");
        }
    }

    private static bool IsTalking()
    {
        var speech = _laptop!._speechVideoClip;
        var clip = _laptop._videoPlayer.clip;
        return _inCall && speech != null && clip != null && clip.Pointer == speech.Pointer;
    }

    /// <summary>Runs every frame.</summary>
    public static void Tick()
    {
        if (_failed || (!_waiting && !_inCall && !_hungUp && !_taken))
        {
            return;
        }

        try
        {
            // Leaving the hideout destroys the laptop
            if (_laptop == null || _laptop._videoPlayer == null)
            {
                _waiting = _inCall = _hungUp = _taken = false;
                _laptop = null;
                _gameScreen = null;
                _gameImage = null;
                Pause();
                return;
            }

            if (!_waiting && !_inCall)
            {
                if (_hungUp && _taken && _useImage)
                {
                    _laptop._sourceImage.texture = Texture2D.blackTexture;
                }
                else
                {
                    GiveBack();
                }

                Pause();
                return;
            }

            // Nobody can see the laptop's picture while it is off
            if (!_laptop.gameObject.activeInHierarchy)
            {
                Pause();
                return;
            }

            Speak();
            Play();
            Take();
            Draw();
        }
        catch (Exception ex)
        {
            _failed = true;
            try
            {
                // At least show what the game shows itself
                GiveBack();
            }
            catch (Exception second)
            {
                _log.LogError(second);
            }

            _log.LogError($"The laptop cannot show The Broker, the conversation still works: {ex}");
        }
    }

    private static void Play()
    {
        if (_idle == null || _talk == null)
        {
            _idlePicture = NewPicture(1280, 720);
            _talkPicture = NewPicture(1280, 720);
            _parking = NewPicture(16, 16);
            _idle = NewPlayer("BrokerIdle", _idleFile, _idlePicture);
            _talk = NewPlayer("BrokerTalk", _talkFile, _talkPicture);
            _startedAt = Time.realtimeSinceStartup;
        }

        if (!_idle.isPlaying)
        {
            _idle.Play();
        }

        if (!_talk.isPlaying)
        {
            _talk.Play();
        }

        if (!_reported && _idle.isPrepared && _talk.isPrepared)
        {
            _reported = true;
            _log.LogInfo($"The Broker's video is running, {_idle.width}x{_idle.height}");
        }
        else if (!_reported && Time.realtimeSinceStartup - _startedAt > 15)
        {
            _reported = true;
            _log.LogError($"The Broker's video did not start. Are broker_idle.webm and broker_talk.webm in {Path.GetDirectoryName(_idleFile)}?");
        }
    }

    private static void Pause()
    {
        if (_idle != null && _idle.isPlaying)
        {
            _idle.Pause();
        }

        if (_talk != null && _talk.isPlaying)
        {
            _talk.Pause();
        }
    }

    /// <summary>Lets the game's own player draw somewhere nobody looks, so its picture can be replaced.</summary>
    private static void Take()
    {
        if (_taken)
        {
            return;
        }

        var game = _laptop!._videoPlayer;
        var image = _laptop._sourceImage;
        _gameImage = image.texture;
        _gameCrop = image.uvRect;
        _gameScreen = game.renderMode == VideoRenderMode.RenderTexture ? game.targetTexture : null;
        _useImage = _gameScreen == null || (_gameImage != null && _gameImage.Pointer == _gameScreen.Pointer);
        if (_gameScreen != null)
        {
            game.targetTexture = _parking;
        }

        _taken = true;
        var size = image.rectTransform.rect;
        _log.LogInfo(
            $"Laptop picture: {game.renderMode}, screen {(_gameScreen != null ? $"{_gameScreen.width}x{_gameScreen.height}" : "none")}, image {size.width:0}x{size.height:0}, crop {_gameCrop.x:0.00} {_gameCrop.y:0.00} {_gameCrop.width:0.00} {_gameCrop.height:0.00}, through the image: {_useImage}"
        );
    }

    private static void GiveBack()
    {
        if (_taken)
        {
            if (_gameScreen != null)
            {
                _laptop!._videoPlayer.targetTexture = _gameScreen;
            }

            _laptop!._sourceImage.texture = _gameImage;
            _laptop._sourceImage.uvRect = _gameCrop;
            if (!_useImage)
            {
                _idle!.targetTexture = _idlePicture;
                _talk!.targetTexture = _talkPicture;
            }
        }

        _taken = false;
        _gameScreen = null;
        _gameImage = null;
    }

    /// <summary>
    /// The game was built without Unity's function to copy one picture into another (Graphics.Blit with a scale), so nothing is copied:
    /// the laptop's image shows our picture, or our player draws straight onto the laptop's screen.
    /// </summary>
    private static void Draw()
    {
        var talking = IsTalking();
        if (_useImage)
        {
            _laptop!._sourceImage.texture = talking ? _talkPicture! : _idlePicture!;
            _laptop._sourceImage.uvRect = new Rect(0, 0, 1, 1);
            return;
        }

        _idle!.targetTexture = talking ? _idlePicture : _gameScreen;
        _talk!.targetTexture = talking ? _gameScreen : _talkPicture;
    }

    private static RenderTexture NewPicture(int width, int height)
    {
        var picture = new RenderTexture(width, height, 0) { hideFlags = HideFlags.HideAndDontSave };
        picture.Create();
        return picture;
    }

    private static VideoPlayer NewPlayer(string name, string file, RenderTexture picture)
    {
        var holder = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(holder);
        var player = holder.AddComponent<VideoPlayer>();
        player.playOnAwake = false;
        player.source = VideoSource.Url;
        player.url = file.Replace('\\', '/');
        player.isLooping = true;
        player.skipOnDrop = true;
        player.renderMode = VideoRenderMode.RenderTexture;
        player.targetTexture = picture;
        return player;
    }
}

/// <summary>Gives <see cref="CallPatches"/> its turn after the game has updated the laptop.</summary>
public class CallScreen(IntPtr pointer) : MonoBehaviour(pointer)
{
    private void LateUpdate()
    {
        var before = System.Diagnostics.Stopwatch.GetTimestamp();
        CallPatches.Tick();
        VisitPatches.Tick();
        StalkPatches.Tick();
        MenuPicture.Tick();
        Portrait.Tick();
        GogglePatches.Tick();
        Cost.Frame(before);
    }
}
