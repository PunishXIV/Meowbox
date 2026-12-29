namespace meowbox;

public static class ReShade
{
    // RESHADE_DISABLE_GRAPHICS_HOOK would crash the game when ReShade is installed as dxgi.dll,
    // so ReShade is pointed at a folder with no effects, presets or add-ons instead.
    public static string CreateDisablingEnvironmentVariable()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "meowbox", "no-reshade");
        Directory.CreateDirectory(folder);

        var config = Path.Combine(folder, "ReShade.ini");
        if(!File.Exists(config))
            File.WriteAllText(config, """
                [INPUT]
                KeyOverlay=0,0,0,0
                KeyEffects=0,0,0,0
                KeyScreenshot=0,0,0,0

                [OVERLAY]
                TutorialProgress=4
                """);

        return $"RESHADE_BASE_PATH_OVERRIDE={folder}";
    }
}
