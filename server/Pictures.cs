using System.Security.Cryptography;
using SPTarkov.Server.Core.Routers;

namespace RedValuables;

/// <summary>
/// The game keeps every picture it has downloaded and never asks for the same address again. So the address is made from
/// the content of the picture, and a changed picture shows up without clearing the cache.
/// </summary>
public static class Pictures
{
    /// <param name="folder">Where the game looks, such as /files/quest/icon</param>
    /// <returns>Address to give to the game</returns>
    public static string Add(ImageRouter router, string folder, string file)
    {
        var name = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(file)))[..24].ToLowerInvariant();
        router.AddRoute($"{folder}/{name}", file);
        return $"{folder}/{name}.png";
    }
}
