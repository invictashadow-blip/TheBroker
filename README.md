# The Broker

A mod for SPT 5.0. It adds 27 rare pieces of contraband, a trader who accepts nothing else, and a seven-part story chapter with its own enemies.

- `server/`: the server mod (C#), with its data, pictures and item bundles
- `client/`: the client plugin (C#, BepInEx 6), with its sounds and videos
- `MANUAL.md`: what the mod does, its settings, how to install and remove it, and credits

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and an SPT 5.0 install that has been started at least once, because the client plugin is built against the files BepInEx makes on the first start.

Run these in the folder of this repository, with the path of your own install:

```
dotnet build server -c Release -o dist/SPT_Runtime/user/mods/TheBroker
dotnet build client -c Release -o dist/BepInEx/plugins/TheBroker -p:BepInEx="C:\SPT\BepInEx"
```

`dist` then has the same layout as the download: copy both folders in it into your SPT folder. The download also has `LICENSE.txt` in both mod folders, and `MANUAL.md` as `README.md` in the server mod's folder.

The server packages come from NuGet. No game or SPT files are part of the code, so the client does not build without an install.

## Licence

MIT for the code and the models made for this mod. `LICENSE.txt` says what it does not cover.
