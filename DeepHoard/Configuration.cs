using Dalamud.Configuration;
using Dalamud.Plugin;
using DeepDungeon.Fsd.Runtime;
using System.Security.Cryptography;

namespace DeepHoard;

[Serializable]
public sealed class Configuration : IPluginConfiguration, IFsdSettingsStore
{
    [NonSerialized]
    private IDalamudPluginInterface? _pluginInterface;

    public int Version { get; set; } = 1;
    public FsdSettings Fsd { get; set; } = new();
    public float MovementYSubtract { get; set; }
    public CombatMode Mode { get; set; } = CombatMode.BuiltIn;
    public bool TravelSpeed { get; set; } = true;
    public bool AutoMeal { get; set; }
    public uint MealId { get; set; }
    public bool MealHq { get; set; }
    public bool CombatDiagnostics { get; set; } = true;
    public bool SingleGcdRecovery { get; set; }
    public bool RestartRsrInAuto { get; set; }
    public bool RecoverRotation { get; set; } = true;
    public bool AutoYAxisAdjustment { get; set; }
    public bool MovementYDisableInParty { get; set; }
    public string CommunityEvidenceInstallationToken { get; set; } = string.Empty;

    public void Initialize(IDalamudPluginInterface pluginInterface)
        => _pluginInterface = pluginInterface ?? throw new ArgumentNullException(nameof(pluginInterface));

    public FsdSettings Load() => Fsd ?? throw new InvalidOperationException("Standalone FSD settings are missing.");

    public void Refresh(FsdSettings settings)
    {
        if (!ReferenceEquals(settings, Fsd))
            throw new InvalidOperationException("Standalone FSD settings store received an unknown settings instance.");
    }

    public void Save(FsdSettings settings)
    {
        if (!ReferenceEquals(settings, Fsd))
            throw new InvalidOperationException("Standalone FSD settings store received an unknown settings instance.");
        (_pluginInterface ?? throw new InvalidOperationException("Standalone configuration is not initialized."))
            .SavePluginConfig(this);
    }

    internal string BackupPath => Path.Combine(_pluginInterface!.GetPluginConfigDirectory(), "BeforeImport.json");

    internal void Import(bool restore, Action refresh)
    {
        string backup = BackupPath;
        string source = restore ? backup : Path.GetFullPath(Path.Combine(
            _pluginInterface!.GetPluginConfigDirectory(), "..", "NewFolder3.json"));
        var current = new ImportSettings(Fsd, MovementYSubtract, AutoYAxisAdjustment,
            MovementYDisableInParty, CombatDiagnostics, RecoverRotation, RestartRsrInAuto);
        ImportSettings.Transfer(source, backup, current, value =>
        {
            value.CopyTo(Fsd);
            MovementYSubtract = value.MovementYSubtract;
            AutoYAxisAdjustment = value.AutoYAxisAdjustment;
            MovementYDisableInParty = value.MovementYDisableInParty;
            CombatDiagnostics = value.CombatDiagnostics ?? CombatDiagnostics;
            RecoverRotation = value.RecoverRotation ?? RecoverRotation;
            RestartRsrInAuto = value.RestartRsrInAuto ?? RestartRsrInAuto;
            refresh();
        }, () => Save(Fsd), restore);
    }

    public string GetOrCreateCommunityEvidenceInstallationToken()
    {
        if (IsLowerHex(CommunityEvidenceInstallationToken, 32))
            return CommunityEvidenceInstallationToken;

        CommunityEvidenceInstallationToken =
            Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        (_pluginInterface ?? throw new InvalidOperationException("Standalone configuration is not initialized."))
            .SavePluginConfig(this);
        return CommunityEvidenceInstallationToken;
    }

    private static bool IsLowerHex(string value, int expectedLength)
    {
        if (value.Length != expectedLength)
            return false;
        foreach (char character in value)
        {
            if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
                return false;
        }
        return true;
    }
}
