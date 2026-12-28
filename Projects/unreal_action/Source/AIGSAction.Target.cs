using UnrealBuildTool;

public class AIGSActionTarget : TargetRules
{
	public AIGSActionTarget(TargetInfo Target) : base(Target)
	{
		Type = TargetType.Game;
		DefaultBuildSettings = BuildSettingsVersion.Latest;
		IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
		ExtraModuleNames.Add("AIGSAction");
	}
}
