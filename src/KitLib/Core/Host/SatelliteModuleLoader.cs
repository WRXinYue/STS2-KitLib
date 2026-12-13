using System.Reflection;
using KitLib.Abstractions.Compat;
using KitLib.Abstractions.Host;
using KitLib.Abstractions.Modding;
using KitLib.Diagnostics;
using KitLib.Settings;

namespace KitLib.Host;

/// <summary>
/// Loads satellite DLLs from the <c>modules</c> folder (mod panel, in-game panel, dev tools).
/// Skips modules that are disabled in settings, missing, have unmet prerequisites, or fail to init.
/// </summary>
internal static class SatelliteModuleLoader {
    internal const string ModulesSubdir = KitLibHostPaths.ModulesSubdir;
    private static Assembly? _devAssembly;

    sealed record ModuleSpec(
        string ModuleId,
        string AssemblyName,
        string? EntryTypeName,
        string[] Requires);

    static readonly ModuleSpec[] LoadOrder = [
        new(ModuleIds.ModPanel, "KitModPanel", "KitLib.ModPanelMod.ModuleEntry", []),
        new(ModuleIds.Hud, "KitLib.Hud", "KitLib.Hud.ModuleEntry", []),
        new(ModuleIds.Dev, "KitLib.Dev", "KitLib.Dev.ModuleEntry", [ModuleIds.Hud]),
    ];

    internal static void LoadBundledModules() {
        var modDir = ModPaths.ResolveModRoot(typeof(MainFile).Assembly);
        if (string.IsNullOrEmpty(modDir)) {
            MainFile.Logger.Warn("Satellite loader: cannot resolve mod directory.");
            return;
        }

        var searchDirs = KitLibHostPaths.EnumerateModuleSearchDirectories(modDir);
        ModAssemblyLoader.EnsureResolveHook(modDir, searchDirs);
        MainFile.Logger.Info(
            $"Satellite loader: modDir={modDir}; searchDirs={searchDirs.Count}.");

        var enabled = SettingsStore.GetResolvedSatelliteModulesEnabled();
        KitLibStartupAudit.Measure("satellite.preload", () => PreloadBundledAssemblies(modDir, enabled));

        var loaded = new List<string>();
        foreach (var spec in LoadOrder) {
            MainFile.Logger.Info($"Satellite loader: trying {spec.ModuleId} ({spec.AssemblyName}.dll).");
            if (TryLoadModule(modDir, spec, enabled))
                loaded.Add(spec.ModuleId);
        }

        if (ModuleCatalog.IsLoaded(ModuleIds.Dev)) {
            var devAssembly = _devAssembly ?? ModAssemblyLoader.GetLoadedAssembly("KitLib.Dev");
            KitLibStartupAudit.Measure("satellite.devWire", () => WireDevModuleDelegates(devAssembly));
            KitLibStartupAudit.Measure("satellite.devHarmony", () => ApplyDevHarmony(devAssembly));
        }

        if (loaded.Count == 0)
            MainFile.Logger.Info("Satellite loader done: no bundled modules loaded.");
        else
            MainFile.Logger.Info($"Satellite loader done: loaded {loaded.Count} — {string.Join(", ", loaded)}.");
    }

    static void PreloadBundledAssemblies(string modDir, IReadOnlyDictionary<string, bool> enabled) {
        // Resolve the dependency before assembly-load callbacks can inspect HUD.
        // Initialization still follows LoadOrder and the normal module policy.
        foreach (var spec in LoadOrder.OrderByDescending(s => s.ModuleId == ModuleIds.Dev)) {
            // Hud references Dev types directly. Resolve the assembly before JIT even when
            // Dev features are off. TryLoadModule still gates its initializer and patches.
            bool hudDependency = spec.ModuleId == ModuleIds.Dev
                && SatelliteModuleLoadPolicy.ShouldLoad(ModuleIds.Hud, enabled, dllExists: true);
            if (!hudDependency && !SatelliteModuleLoadPolicy.ShouldLoad(spec.ModuleId, enabled, dllExists: true))
                continue;
            TryPreloadAssembly(modDir, spec.AssemblyName);
        }
    }

    static void TryPreloadAssembly(string modDir, string assemblyName) {
        var path = ResolveSatelliteAssemblyPath(modDir, assemblyName);
        if (path is null)
            return;

        try {
            ModAssemblyLoader.LoadFromModPath(path);
        }
        catch (Exception ex) {
            if (Sts2RuntimeProfile.Platform == Sts2Platform.Android)
                KitLog.Debug($"Preload {assemblyName} failed — {ex.Message}");
            else
                KitLog.Warn($"Preload {assemblyName} failed — {ex.Message}");
        }
    }

    static void LogModuleSkip(string moduleId, string reason) {
        var message = $"Module {moduleId} skipped — {reason}";
        if (Sts2RuntimeProfile.Platform == Sts2Platform.Android)
            KitLog.Debug(message);
        else
            KitLog.Warn(message);
    }

    static void LogModuleFailure(string moduleId, string reason) {
        var message = $"Module {moduleId} init failed — skipped ({reason})";
        if (Sts2RuntimeProfile.Platform == Sts2Platform.Android)
            KitLog.Debug(message);
        else
            KitLog.Warn(message);
    }

    static bool TryLoadModule(string modDir, ModuleSpec spec, IReadOnlyDictionary<string, bool> enabled) {
        if (!Sts2RuntimeProfile.AllowHighRiskModules && spec.ModuleId == ModuleIds.Dev) {
            LogModuleSkip(spec.ModuleId, $"unverified STS2 version {Sts2RuntimeProfile.RawVersion ?? "?"}.");
            return false;
        }

        if (ModuleCatalog.IsLoaded(spec.ModuleId)) {
            KitLog.Info($"Module {spec.ModuleId} already active — skipping load.");
            return true;
        }

        var dllExists = ModuleAssemblyExists(modDir, spec.AssemblyName);
        if (!dllExists) {
            var productId = KitLibProductIds.TryGetProductIdForModule(spec.ModuleId);
            KitLog.Info(
                productId is null
                    ? $"Module {spec.ModuleId} not present ({spec.AssemblyName}.dll)."
                    : $"Module {spec.ModuleId} not present ({spec.AssemblyName}.dll) — install product {productId} to enable.");
            return false;
        }

        if (!SatelliteModuleLoadPolicy.ShouldLoad(spec.ModuleId, enabled, dllExists)) {
            KitLog.Info($"Module {spec.ModuleId} disabled in settings — skipping load.");
            return false;
        }

        foreach (var required in spec.Requires) {
            if (!ModuleCatalog.IsLoaded(required)) {
                LogModuleSkip(spec.ModuleId, $"prerequisite {required} is not loaded.");
                return false;
            }
        }

        try {
            return KitLibStartupAudit.Measure($"satellite.{spec.ModuleId}", () => LoadModuleCore(modDir, spec));
        }
        catch (TargetInvocationException ex) {
            LogModuleFailure(spec.ModuleId, ex.InnerException?.Message ?? ex.Message);
            return false;
        }
        catch (Exception ex) {
            LogModuleFailure(spec.ModuleId, ex.Message);
            return false;
        }
    }

    static bool LoadModuleCore(string modDir, ModuleSpec spec) {
        try {
            KitLog.Info($"Satellite loader: loading {spec.AssemblyName}.dll assembly file.");
            var assembly = LoadAssembly(modDir, spec.AssemblyName, spec.ModuleId);
            if (assembly == null)
                return false;
            AssociateSatelliteAssembly(assembly);
            KitLog.Info($"Satellite loader: {spec.AssemblyName} assembly loaded.");

            if (spec.EntryTypeName == null) {
                ModuleCatalog.Announce(spec.ModuleId);
                KitLog.Info($"Loaded passive module {spec.ModuleId}.");
                return true;
            }

            KitLog.Info($"Satellite loader: resolving entry {spec.EntryTypeName}.");
            var entryType = assembly.GetType(spec.EntryTypeName, throwOnError: false);
            if (entryType == null) {
                LogModuleSkip(spec.ModuleId, $"entry type {spec.EntryTypeName} not found.");
                return false;
            }

            var init = entryType.GetMethod(
                "Initialize",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (init == null) {
                LogModuleSkip(spec.ModuleId, "Initialize() not found.");
                return false;
            }

            init.Invoke(null, null);

            if (spec.ModuleId == ModuleIds.Dev)
                _devAssembly = assembly;

            if (!ModuleCatalog.IsLoaded(spec.ModuleId))
                ModuleCatalog.Announce(spec.ModuleId);
            return ModuleCatalog.IsLoaded(spec.ModuleId);
        }
        catch (TargetInvocationException ex) {
            LogModuleFailure(spec.ModuleId, ex.InnerException?.Message ?? ex.Message);
            return false;
        }
        catch (Exception ex) {
            LogModuleFailure(spec.ModuleId, ex.Message);
            return false;
        }
    }

    static void WireDevModuleDelegates(Assembly? devAssembly) {
        if (devAssembly == null) {
            KitLog.Warn($"KitLib.Dev assembly not resolved — Dev runtime wiring skipped.");
            return;
        }

        var bootstrap = devAssembly.GetType("KitLib.Dev.ModuleBootstrap", throwOnError: false);
        if (bootstrap == null) {
            KitLog.Warn($"KitLib.Dev.ModuleBootstrap not found.");
            return;
        }

        var complete = bootstrap.GetMethod(
            "Complete",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        if (complete != null)
            KitLibHost.RequestDevBootstrap = () => complete.Invoke(null, null);

        KitLibHost.EnsureDevHarmonyApplied = () => ApplyDevHarmony(devAssembly);

        var adopt = bootstrap.GetMethod(
            "AdoptPinnedModDataDir",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (adopt != null) {
            if (!DataPaths.TryGetPinnedBaseDir(out var modDataDir))
                modDataDir = KitLibHost.ModDataDir;
            adopt.Invoke(null, [modDataDir]);
        }

        DataPaths.TryGetPinnedBaseDir(out var wiredDir);
    }

    static void ApplyDevHarmony(Assembly? devAssembly) {
        if (devAssembly == null)
            return;
        KitLibHarmony.Apply(devAssembly, ModuleIds.Dev);
        MarkDevHarmonyAppliedOnBootstrap(devAssembly);
    }

    static void MarkDevHarmonyAppliedOnBootstrap(Assembly devAssembly) {
        var bootstrap = devAssembly.GetType("KitLib.Dev.ModuleBootstrap", throwOnError: false);
        var mark = bootstrap?.GetMethod(
            "MarkHarmonyAppliedByHost",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        mark?.Invoke(null, null);
    }

    internal static bool IsSatelliteDllPresent(string moduleId) {
        var assemblyName = TryGetAssemblyName(moduleId);
        if (assemblyName == null)
            return false;
        var modDir = ModPaths.ResolveModRoot(typeof(MainFile).Assembly);
        return !string.IsNullOrEmpty(modDir) && ModuleAssemblyExists(modDir, assemblyName);
    }

    /// <summary>Assembly file name for a satellite module id (module ids differ from DLL names for the mod panel).</summary>
    internal static string? TryGetAssemblyName(string moduleId) {
        foreach (var spec in LoadOrder) {
            if (string.Equals(spec.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase))
                return spec.AssemblyName;
        }
        return null;
    }

    static bool ModuleAssemblyExists(string modDir, string assemblyName) =>
        ResolveSatelliteAssemblyPath(modDir, assemblyName) is not null;

    static Assembly? LoadAssembly(string modDir, string assemblyName, string moduleId) {
        var path = ResolveSatelliteAssemblyPath(modDir, assemblyName);
        if (path is null)
            return null;

        try {
            return ModAssemblyLoader.LoadFromModPath(path);
        }
        catch (ReflectionTypeLoadException ex) {
            var details = string.Join("; ", ex.LoaderExceptions?.Select(e => e?.Message) ?? []);
            LogModuleSkip(moduleId, $"failed to load {assemblyName} ({details}).");
            return null;
        }
    }

    static string? ResolveSatelliteAssemblyPath(string modDir, string assemblyName) =>
        KitLibHostPaths.TryResolveSatelliteAssemblyPath(modDir, assemblyName);

    static void AssociateSatelliteAssembly(Assembly assembly) {
        if (assembly == typeof(MainFile).Assembly)
            return;

        ModAssemblyAssociation.Associate(MainFile.ModID, assembly);
    }
}
