using UnrealBuildTool;

public class SkybreakEditorTarget : TargetRules
{
    public SkybreakEditorTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.V6;
        IncludeOrderVersion = EngineIncludeOrderVersion.Unreal5_7;
        ExtraModuleNames.Add("Skybreak");
    }
}
