#include "AIGSHealthComponent.h"
#include "Misc/AutomationTest.h"

#if WITH_DEV_AUTOMATION_TESTS

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FAIGSHealthRules, "AIGS.Foundation.Health.Rules", EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ProductFilter)

bool FAIGSHealthRules::RunTest(const FString&)
{
	UAIGSHealthComponent* H = NewObject<UAIGSHealthComponent>();
	H->MaxHealth = 30.f;
	H->Team = 1;
	H->Revive();		// the engine allows InitializeComponent only for a registered component; the kit's tests cover that path
	TestTrue("own team is ignored", H->Take(10.f, 1, nullptr) == EAIGSHitOutcome::Ignored);
	TestTrue("negative damage is ignored", H->Take(-5.f, 2, nullptr) == EAIGSHitOutcome::Ignored);
	TestTrue("damage", H->Take(10.f, 2, nullptr) == EAIGSHitOutcome::Damaged);
	TestEqual("health", H->GetHealth(), 20.f);
	H->MakeInvincible(1.f);
	H->MakeInvincible(0.1f);
	TestTrue("invincible", H->Take(10.f, 2, nullptr) == EAIGSHitOutcome::Ignored);
	H->Advance(0.5f);
	TestTrue("the longer time counts", H->Take(10.f, 2, nullptr) == EAIGSHitOutcome::Ignored);
	H->Advance(0.6f);
	TestTrue("kill", H->Take(100.f, 2, nullptr) == EAIGSHitOutcome::Killed);
	TestTrue("dead bodies take nothing", H->Take(1.f, 2, nullptr) == EAIGSHitOutcome::Ignored);
	H->Revive();
	TestEqual("revived", H->GetHealth(), 30.f);
	return true;
}

#endif
