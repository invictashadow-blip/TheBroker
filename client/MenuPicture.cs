using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Settings;
using EFT.UI;
using SPTushonka.Common.Http;
using UnityEngine;
using UnityEngine.UI;

namespace RedValuables.Client;

/// <summary>
/// The reward for the whole chapter: its picture behind the main menu. The game's own backgrounds are scenes with a camera of
/// their own. The picture gets a camera that draws right after that one, so it covers the scene and every menu stays on top.
/// It is an entry in the game's own list of backgrounds (Settings, Game), which is there once the chapter is finished. The server
/// adds the entry as another Factory. Here it gets a kind of its own, so that the game can tell the two apart.
/// </summary>
internal static class MenuPicture
{
    private static ManualLogSource _log = null!;
    /// <summary>Not one of the game's own kinds. The server has the name for this number (BackgroundPatch).</summary>
    private const EEnvironmentUIType Ours = (EEnvironmentUIType)7707;
    private const string BackgroundId = "39f0456e89e9887decb2a6f2";
    /// <summary>The hunters' clothes for the player (Wardrobe.cs on the server).</summary>
    private static readonly string[] Outfits = ["62516ad79ea3bf87e7aa08dd", "a5a819bc08ac6ad5aa761a9b", "17748d26f3d460eea60212a0", "ea4aeac489e550ef7c5b623b"];
    private static string _file = "";

    private static EnvironmentUI? _environment;
    private static float _lookAgain;
    private static bool _wasShown;
    private static bool _broken;
    /// <summary>What the server said: 1 = unlocked, 2 = chosen in the settings, 3 = finished just now, so it is to be chosen. Back to -1 once that is taken care of.</summary>
    private static volatile int _answer = -1;
    /// <summary>When the game starts it reads the chosen entry before that has our kind, and shows the Factory it stands for.</summary>
    private static bool _standIn;
    private static volatile bool _asking;
    /// <summary>The game is telling the server that the background has been chosen.</summary>
    private static Il2CppSystem.Threading.Tasks.Task? _choosing;
    private static Il2CppSystem.Threading.Tasks.Task? _setting;

    private static Camera? _camera;
    private static RectTransform? _canvas;
    private static RawImage? _picture;
    private static float _bright = 1;

    /// <summary>The profiles that have been told about the clothes.</summary>
    private static ConfigEntry<string> _told = null!;

    public static void Enable(string folder, ConfigFile config, ManualLogSource log)
    {
        _told = config.Bind("Main menu", "Told about the clothes", "", new ConfigDescription("Already done.", null, new ConfigurationManagerAttributes { Browsable = false }));
        _file = Path.Combine(folder, "menu_background.jpg");
        _log = log;
    }

    public static void Tick()
    {
        if (_broken || _file == "")
        {
            return;
        }

        try
        {
            Update();
        }
        catch (Exception ex)
        {
            _broken = true;
            if (_camera != null)
            {
                _camera.gameObject.SetActive(false);
            }

            _log.LogError($"The picture of the chapter stays out of the main menu: {ex}");
        }
    }

    private static void Update()
    {
        if (_environment == null)
        {
            Hide();
            if (Time.unscaledTime < _lookAgain || Singleton<GameWorld>.Instantiated)
            {
                return;
            }

            _lookAgain = Time.unscaledTime + 2;
            var found = UnityEngine.Object.FindFirstObjectByType<EnvironmentUI>();
            if (found != null && Register(found))
            {
                _environment = found;
            }

            return;
        }

        var scene = _environment._currentEnvironment;
        var own = scene == null ? null : scene.GetComponentInChildren<Camera>(true);
        var shown = _environment.IsActive && own != null && own.isActiveAndEnabled;
        if (shown && !_wasShown)
        {
            // The game can have read its entries anew since
            Register(_environment);
            Ask();
        }

        _wasShown = shown;
        if (shown && _answer >= 0)
        {
            var answer = _answer;
            _answer = -1;
            if (answer > 0)
            {
                Unlock();
                Tell();
            }

            // Only once, so that somebody who tries out another background is not sent back to the saved one
            if (_standIn && answer == 2 && _environment._currentEnvironmentUiType == EEnvironmentUIType.FactoryEnvironmentUiType)
            {
                _environment._currentEnvironmentUiType = Ours;
            }

            _standIn = false;
            if (answer == 3)
            {
                Choose(_environment);
            }
        }

        if (_choosing is { IsCompleted: true } && (_setting is null || _setting.IsCompleted))
        {
            if (_setting is not null)
            {
                Singleton<SettingsManager>.Instance.Game.Save();
            }

            _choosing = _setting = null;
            // The server only notes that it has been chosen when it is asked again
            Ask();
        }

        if (!shown || _environment._currentEnvironmentUiType != Ours)
        {
            Hide();
            return;
        }

        if (_camera == null)
        {
            Create(own!);
        }

        _camera!.depth = own!.depth + 0.5f;
        if (!_camera.gameObject.activeSelf)
        {
            _camera.gameObject.SetActive(true);
        }

        // Fills the screen whatever its shape, and drifts a little so that it does not look frozen
        var screen = _canvas!.rect.size;
        var texture = _picture!.texture;
        var zoom = Mathf.Max(screen.x / texture.width, screen.y / texture.height) * (1.05f + 0.02f * Mathf.Sin(Time.unscaledTime * 0.11f));
        var size = new Vector2(texture.width * zoom, texture.height * zoom);
        _picture.rectTransform.sizeDelta = size;
        _picture.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(Time.unscaledTime * 0.07f) * (size.x - screen.x) * 0.3f, 0);
        // Darker behind the other screens, where there is more to read
        _bright = Mathf.MoveTowards(_bright, _environment._isMainScreen ? 1 : 0.5f, Time.unscaledDeltaTime * 1.5f);
        _picture.color = new Color(_bright, _bright, _bright, 1);
    }

    /// <summary>Gives our entry its own kind, and that kind a scene to load. False while the game has not read its entries yet.</summary>
    private static bool Register(EnvironmentUI environment)
    {
        if (!Singleton<CustomizationSolver>.Instantiated)
        {
            return false;
        }

        if (!Singleton<CustomizationSolver>.Instance._environmentUis.TryGetValue(new MongoID(BackgroundId), out var entry) || entry is null)
        {
            // The server part is older or missing. No entry, no picture
            _log.LogWarning("The server does not know the background of the chapter");
            _broken = true;
            return false;
        }

        if (entry.EnvironmentUIType != Ours)
        {
            entry.EnvironmentUIType = Ours;
            _standIn = true;
            _log.LogInfo("The background of the chapter is known to the game");
        }

        var scenes = environment._environments;
        if (scenes.All(scene => scene.Type != Ours))
        {
            var more = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EnvironmentUI.EnvironmentData>(scenes.Length + 1);
            for (var i = 0; i < scenes.Length; i++)
            {
                more[i] = scenes[i];
            }

            var factory = scenes.First(scene => scene.Type == EEnvironmentUIType.FactoryEnvironmentUiType);
            more[scenes.Length] = new EnvironmentUI.EnvironmentData { Type = Ours, SceneName = factory.SceneName };
            environment._environments = more;
        }

        return true;
    }

    /// <summary>For a chapter finished just now. The game asks the server what is unlocked only when it starts.</summary>
    private static void Unlock()
    {
        var solver = Singleton<CustomizationSolver>.Instance;
        var unlocked = new Il2CppSystem.Collections.Generic.List<AvailableCustomization>();
        foreach (var text in Outfits.Prepend(BackgroundId))
        {
            var id = new MongoID(text);
            if (!solver.IsCustomizationAvailable(id))
            {
                unlocked.Add(new AvailableCustomization(id, text == BackgroundId ? ECustomizationType.Environment : ECustomizationType.Suite, ECustomizationSource.Achievement));
            }
        }

        if (unlocked.Count == 0)
        {
            return;
        }

        solver.SetAvailableCustomizations(unlocked.Cast<Il2CppSystem.Collections.Generic.IEnumerable<AvailableCustomization>>(), false);
        _log.LogInfo("The background of the chapter and the hunters' clothes are unlocked");
    }

    /// <summary>The game says nothing about new clothes. Once for each profile, also for those who finished the chapter before 1.1.0.</summary>
    private static void Tell()
    {
        try
        {
            if (!TarkovApplication.Exist(out var app) || app.Session?.Profile?.Id is not { } id || _told.Value.Contains(id))
            {
                return;
            }

            NotificationManager.DisplaySingletonNotification("New clothes: the hunters' black outfits, light and heavy. Change your clothes on the character screen to wear them.", ENotificationDurationType.Long);
            _told.Value = _told.Value == "" ? id : $"{_told.Value},{id}";
            _log.LogInfo("The player has been told about the hunters' clothes");
        }
        catch (Exception ex)
        {
            _log.LogError($"No message about the new clothes: {ex}");
        }
    }

    /// <summary>
    /// Right after the chapter it becomes the background by itself, once, in the same steps as in the game's settings: the profile, the
    /// setting and the scene. After that it can be changed there like any other.
    /// </summary>
    private static void Choose(EnvironmentUI environment)
    {
        try
        {
            if (!TarkovApplication.Exist(out var app) || app.Session is not { } session || session.Profile is not { } profile)
            {
                return;
            }

            _choosing = EnvironmentCustomizationSelection.TrySaveAsync(session, profile, Ours);
            _setting = Singleton<SettingsManager>.Instance.Game.Settings.EnvironmentUiType.SetValue(Ours);
            environment.SetEnvironmentAsync(Ours);
            _log.LogInfo("The chapter is finished, its picture is the background now");
        }
        catch (Exception ex)
        {
            _log.LogError($"The background can only be chosen in the game's settings: {ex}");
        }
    }

    private static void Hide()
    {
        if (_camera != null && _camera.gameObject.activeSelf)
        {
            _camera.gameObject.SetActive(false);
        }
    }

    private static void Create(Camera own)
    {
        const int layer = 5;
        var holder = new GameObject("The Broker menu picture") { hideFlags = HideFlags.HideAndDontSave };
        holder.transform.position = new Vector3(0, -5000, 0);
        _camera = holder.AddComponent<Camera>();
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = Color.black;
        _camera.cullingMask = 1 << layer;
        _camera.nearClipPlane = 0.1f;
        _camera.farClipPlane = 5;
        _camera.allowHDR = false;
        _camera.allowMSAA = false;
        _camera.useOcclusionCulling = false;

        var sheet = new GameObject("Canvas") { layer = layer, hideFlags = HideFlags.HideAndDontSave };
        sheet.transform.SetParent(holder.transform, false);
        var canvas = sheet.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = _camera;
        canvas.planeDistance = 1;
        _canvas = sheet.GetComponent<RectTransform>();

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(_file)))
        {
            throw new InvalidDataException($"{_file} is not a picture");
        }

        var picture = new GameObject("Picture") { layer = layer, hideFlags = HideFlags.HideAndDontSave };
        picture.transform.SetParent(sheet.transform, false);
        _picture = picture.AddComponent<RawImage>();
        _picture.texture = texture;
        _picture.raycastTarget = false;
        _log.LogInfo("Main menu picture made. Cameras: " + string.Join(", ", Camera.allCameras.Select(camera => $"{camera.name} {camera.depth}")) + $", the scene's own: {own.name} {own.depth}");
    }

    /// <summary>Asks the server whether the background is unlocked and chosen, every time the menu comes back.</summary>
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
                var answer = int.TryParse(RequestHandler.PostJson("/redvaluables/finished", "{}").Trim(), out var state) ? state : 0;
                Portrait.Finished(answer > 0);
                _answer = answer;
            }
            catch (Exception ex)
            {
                _log.LogWarning($"Could not ask for the background of the chapter: {ex.Message}");
            }
            finally
            {
                _asking = false;
            }
        });
    }
}
