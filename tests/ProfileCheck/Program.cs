using CatCursor.WinUI;

var root = Directory.CreateTempSubdirectory("CatCursor-Profiles-");
Environment.SetEnvironmentVariable("CAT_CURSOR_WINUI_PROFILE", root.FullName);
string path = Path.Combine(root.FullName, "settings.json");
try
{
    File.WriteAllText(path, """
        {"Size":81,"IdleToy":"mouse","AllowSleep":false,
         "Styles":{"midnight":{"eyeSize":1.12,"pattern":1,"animal":"cat"}}}
        """);
    var original = PreviewSettings.Load();
    if (original.GetStyle("midnight").pattern != Pattern.tabby ||
        original.GetStyle("midnight").eyeSize != 1.12f ||
        original.Behavior != new PetBehavior(Plaything.mouse, false))
        throw new Exception("Legacy profile was not loaded");
    var cat = original.WithBehavior(new(Plaything.yarn, true));
    var fox = cat with { PetId = "fox" };
    if (fox.Behavior != original.Behavior)
        throw new Exception("Behavior leaked between pets");
    var value = fox.WithBehavior(new(Plaything.fish, false)).WithoutStyle("midnight").ResetPreferences();
    var writer = new ProfileWriter();
    writer.Update(value with { Size = 109 });
    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        if (await writer.FlushAsync())
            throw new Exception("Locked profile reported as saved");
    }
    if (PreviewSettings.Load().Size != 81 || !await writer.FlushAsync())
        throw new Exception("Retry failed");
    var loaded = PreviewSettings.Load();
    if (loaded.Size != 109 || loaded.Behavior != new PetBehavior(Plaything.fish, false) ||
        (loaded with { PetId = "midnight" }).Behavior != new PetBehavior(Plaything.yarn, true))
        throw new Exception("Profile round trip failed");
    writer.Update(loaded with { Size = 91 });
    Task<bool> delayed;
    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        delayed = writer.FlushAsync();
        await Task.Delay(50);
        writer.Update(loaded with { Size = 92 });
    }
    if (!await delayed || !await writer.FlushAsync() || PreviewSettings.Load().Size != 92)
        throw new Exception("Lost last edit while closing");
    Console.WriteLine("Legacy profile, behavior isolation, reset, lock and final write passed.");
}
finally
{
    File.Delete(path);
    root.Delete();
}

static class Lang { public static string L(string key) => key; }
enum Plaything { none, any, yarn, mouse, feather, fish }
