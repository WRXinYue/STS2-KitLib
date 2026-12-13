namespace KitLib.SmokeMod.Tests;

internal static class SmokeModPaths {
    static string Profile => Environment.GetEnvironmentVariable("STS2_PROFILE") ?? "beta";

    internal static string CompatTarget => System.Xml.Linq.XDocument
        .Load(Path.Combine(RepoRoot, "eng", "Sts2Refs.props"))
        .Descendants(Profile == "stable" ? "KitLibSts2RefsStableVersion" : "KitLibSts2RefsBetaVersion").Single().Value;

    public static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    public static string BundleDir => Path.Combine(RepoRoot, "build",
        Environment.GetEnvironmentVariable("KITLIB_RELEASE_TEST") == "1" ? "KitLib-release" : "KitLib");

    public static string ModDir => Path.Combine(RepoRoot, "build", "samples", "KitLibSmokeMod");

    public static string ModDll =>
        Environment.GetEnvironmentVariable("KITLIB_SMOKE_MOD_DLL")
        ?? Path.Combine(ModDir, "KitLibSmokeMod.dll");

    public static string Manifest => Path.Combine(ModDir, "mod_manifest.json");

    public static string KitLibDll {
        get {
            if (Environment.GetEnvironmentVariable("KITLIB_DLL") is { Length: > 0 } fromEnv)
                return Path.GetFullPath(fromEnv);

            return Path.Combine(BundleDir, "lib", CompatTarget, "KitLib.Core.dll");
        }
    }

    public static string AbstractionsDll =>
        Path.Combine(Path.GetDirectoryName(KitLibDll)!, "KitLib.Abstractions.dll");

    public static string Sts2DataDir {
        get {
            var fromEnv = Environment.GetEnvironmentVariable("KITLIB_STS2_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return Path.GetFullPath(fromEnv);

            return Path.Combine(
                RepoRoot,
                "eng",
                "sts2-refs",
                CompatTarget,
                "data_sts2_windows_x86_64");
        }
    }

    public static bool RuntimeLoadSupported =>
        File.Exists(ModDll)
        && File.Exists(Manifest)
        && File.Exists(KitLibDll)
        && File.Exists(AbstractionsDll)
        && File.Exists(Path.Combine(Sts2DataDir, "sts2.dll"));
}
