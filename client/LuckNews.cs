using System.Text.Json;
using BepInEx.Logging;
using SPTushonka.Common.Http;

namespace RedValuables.Client;

/// <summary>Tells the server what counts for the bad luck protection: opened safes and finds. Never on the game's own thread, so nothing stutters.</summary>
internal static class LuckNews
{
    private static readonly Lock Sending = new();
    // Kept until they have run, or they could be cleaned up before
    private static readonly HashSet<System.Threading.Timer> Waiting = [];
    private static ManualLogSource _log = null!;

    public static void Enable(ManualLogSource log) => _log = log;

    public static void Opened(string safe) => Send(new { Safe = safe, Found = false });

    public static void Found() => Send(new { Safe = "", Found = true });

    private static void Send(object news)
    {
        var json = JsonSerializer.Serialize(news);
        System.Threading.Timer? timer = null;
        timer = new System.Threading.Timer(_ =>
        {
            try
            {
                lock (Sending)
                {
                    RequestHandler.PostJson("/redvaluables/luck", json);
                }
            }
            catch (Exception ex)
            {
                _log.LogError($"The server was not told about a safe or a find: {ex.GetBaseException().Message}");
            }

            lock (Waiting)
            {
                Waiting.Remove(timer!);
            }

            timer!.Dispose();
        });
        lock (Waiting)
        {
            Waiting.Add(timer);
        }

        timer.Change(0, Timeout.Infinite);
    }
}
