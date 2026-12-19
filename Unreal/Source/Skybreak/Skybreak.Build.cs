using UnrealBuildTool;

public class Skybreak : ModuleRules
{
    public Skybreak(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new[] { "Core", "CoreUObject", "Engine", "PhysicsCore", "InputCore", "AIModule", "NavigationSystem", "NetCore" });
        PrivateDependencyModuleNames.AddRange(new[] { "Slate", "SlateCore", "UMG", "Sockets", "Networking", "AudioMixer" });
    }
}
