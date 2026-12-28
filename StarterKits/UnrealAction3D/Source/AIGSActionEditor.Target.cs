using UnrealBuildTool;

public class AIGSActionEditorTarget : TargetRules
{
	public AIGSActionEditorTarget(TargetInfo Target) : base(Target)
	{
		Type = TargetType.Editor;
		DefaultBuildSettings = BuildSettingsVersion.Latest;
		IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
		ExtraModuleNames.Add("AIGSAction");
	}
}
