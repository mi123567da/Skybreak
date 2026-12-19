using UnrealBuildTool;

public class SkybreakTarget : TargetRules
{
    public SkybreakTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Game;
        DefaultBuildSettings = BuildSettingsVersion.V6;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_7;
        ExtraModuleNames.Add("Skybreak");
    }
}
