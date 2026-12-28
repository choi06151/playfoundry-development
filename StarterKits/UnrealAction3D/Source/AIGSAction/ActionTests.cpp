#include "ActionCharacters.h"
#include "Components/BoxComponent.h"
#include "Engine/Engine.h"
#include "Engine/World.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/WorldSettings.h"
#include "Misc/AutomationTest.h"

#if WITH_DEV_AUTOMATION_TESTS

namespace
{
	/** A real game world with physics and a floor, stepped by hand: 60 frames per second whatever the computer does. */
	struct FPlay
	{
		UWorld* World;

		FPlay()
		{
			World = UWorld::CreateWorld(EWorldType::Game, false);
			GEngine->CreateNewWorldContext(EWorldType::Game).SetCurrentWorld(World);
			World->InitializeActorsForPlay(FURL());
			World->GetWorldSettings()->NotifyBeginPlay();	// without a game mode World->BeginPlay does nothing and no actor would ever tick
			AActor* Floor = World->SpawnActor<AActor>();
			UBoxComponent* Box = NewObject<UBoxComponent>(Floor);
			Box->SetBoxExtent(FVector(5000.f, 5000.f, 50.f));
			Box->SetCollisionProfileName(TEXT("BlockAll"));
			Floor->SetRootComponent(Box);
			Box->RegisterComponent();
			Floor->SetActorLocation(FVector(0.f, 0.f, -50.f));
		}
		~FPlay()
		{
			GEngine->DestroyWorldContext(World);
			World->DestroyWorld(false);
		}
		void Run(float Seconds, TFunction<void()> Each = nullptr)
		{
			for (float T = 0.f; T < Seconds; T += 1.f / 60.f)
			{
				if (Each) Each();
				World->Tick(LEVELTICK_All, 1.f / 60.f);
				++GFrameCounter;
			}
		}
		template <class T> T* Spawn(const FVector& At, const FRotator& Facing = FRotator::ZeroRotator)
		{
			T* A = World->SpawnActor<T>(At, Facing);
			A->GetCharacterMovement()->bRunPhysicsWithNoController = true;
			A->GetCharacterMovement()->SetDefaultMovementMode();	// without a controller the mode stays None
			return A;
		}
	};
}

#define AIGS_TEST(Class, Name) IMPLEMENT_SIMPLE_AUTOMATION_TEST(Class, Name, EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ProductFilter) bool Class::RunTest(const FString&)

AIGS_TEST(FActionMove, "AIGS.Action.PlayerMovesAndDashes")
{
	FPlay Play;
	APlayerCharacter* P = Play.Spawn<APlayerCharacter>(FVector(0.f, 0.f, 100.f));
	Play.Run(0.5f);
	TestTrue("stands on the floor", P->GetCharacterMovement()->IsMovingOnGround());
	const FVector From = P->GetActorLocation();
	Play.Run(1.f, [P] { P->Move(FVector::ForwardVector); });
	TestTrue("walks forward", P->GetActorLocation().X - From.X > 350.f);
	const float Before = P->GetActorLocation().X;
	TestTrue("dash starts", P->Dash());
	TestTrue("dash is invincible", P->Health->Take(10.f, 2, nullptr) == EAIGSHitOutcome::Ignored);
	TestFalse("dash has a cooldown", P->Dash());
	Play.Run(0.3f);
	TestTrue("dash covers ground", P->GetActorLocation().X - Before > 200.f);
	return true;
}

AIGS_TEST(FActionAttack, "AIGS.Action.AttackHitsOncePerSwingAndKills")
{
	FPlay Play;
	APlayerCharacter* P = Play.Spawn<APlayerCharacter>(FVector(0.f, 0.f, 100.f));
	AEnemyCharacter* E = Play.Spawn<AEnemyCharacter>(FVector(130.f, 0.f, 100.f));
	Play.Run(0.2f);
	TestTrue("attack starts", P->Attack());
	Play.Run(0.3f);
	TestEqual("one hit per swing", E->Health->GetHealth(), 20.f);
	TWeakObjectPtr<AEnemyCharacter> Weak(E);
	P->Attack();
	Play.Run(0.3f);
	TestTrue("the enemy is gone", !Weak.IsValid() || Weak->IsActorBeingDestroyed());
	return true;
}

AIGS_TEST(FActionEnemy, "AIGS.Action.EnemyChasesWindsUpAndHits")
{
	FPlay Play;
	APlayerCharacter* P = Play.Spawn<APlayerCharacter>(FVector(0.f, 0.f, 100.f));
	AEnemyCharacter* E = Play.Spawn<AEnemyCharacter>(FVector(800.f, 0.f, 100.f));
	E->Target = P;
	float HitAt = -1.f, InReachAt = -1.f, T = 0.f;
	Play.Run(5.f, [&] {
		T += 1.f / 60.f;
		if (InReachAt < 0.f && FVector::Dist2D(E->GetActorLocation(), P->GetActorLocation()) <= E->Reach) InReachAt = T;
		if (HitAt < 0.f && P->Health->GetHealth() < 100.f) HitAt = T;
	});
	TestTrue("the enemy came", InReachAt > 0.f);
	TestTrue("it hit", HitAt > 0.f);
	TestTrue("only after the wind-up", HitAt - InReachAt >= E->WindupSeconds - 0.05f);
	return true;
}

AIGS_TEST(FActionSight, "AIGS.Action.EnemyWaitsUntilThePlayerIsNearOrHitsIt")
{
	FPlay Play;
	APlayerCharacter* P = Play.Spawn<APlayerCharacter>(FVector(0.f, 0.f, 100.f));
	AEnemyCharacter* E = Play.Spawn<AEnemyCharacter>(FVector(1500.f, 0.f, 100.f));
	E->Target = P;
	E->SightRange = 800.f;
	Play.Run(1.f);
	TestTrue("waits while the player is far", FMath::Abs(E->GetActorLocation().X - 1500.f) < 5.f);
	E->Health->Take(5.f, 1, P);
	Play.Run(1.f);
	TestTrue("a hit wakes it", E->GetActorLocation().X < 1400.f);
	return true;
}

AIGS_TEST(FActionMarkers, "AIGS.Action.WorldMarkersAreReadAndHidden")
{
	FPlay Play;
	auto Mark = [&Play](std::initializer_list<const TCHAR*> Tags, const FVector& At)
	{
		AActor* A = Play.World->SpawnActor<AActor>();
		USceneComponent* Root = NewObject<USceneComponent>(A);
		A->SetRootComponent(Root);
		Root->RegisterComponent();
		A->SetActorLocation(At);
		for (const TCHAR* T : Tags) A->Tags.Add(T);
		return A;
	};
	AActor* Boss = Mark({TEXT("worldstudio"), TEXT("boss")}, FVector(500.f, 0.f, 0.f));
	Mark({TEXT("worldstudio"), TEXT("enemy")}, FVector(0.f, 300.f, 0.f));
	AActor* Prop = Mark({TEXT("worldstudio"), TEXT("prop")}, FVector::ZeroVector);
	Mark({TEXT("boss")}, FVector::ZeroVector);	// not from World Studio
	const TArray<FActionMarker> Found = AActionGameMode::TakeMarkers(*Play.World);
	TestEqual("one boss and one enemy", Found.Num(), 2);
	const FActionMarker* B = Found.FindByPredicate([](const FActionMarker& M) { return M.bBoss; });
	TestTrue("the boss stands at its marker", B && B->At.Equals(FVector(500.f, 0.f, 0.f), 1.f));
	TestTrue("its proxy is hidden", Boss->IsHidden());
	TestFalse("props stay visible", Prop->IsHidden());
	return true;
}

AIGS_TEST(FActionSky, "AIGS.Action.ALevelWithoutASkyGetsOneOnce")
{
	FPlay Play;
	TestTrue("the first call adds a sky", AActionGameMode::EnsureSky(*Play.World));
	TestFalse("a level with a sky is left alone", AActionGameMode::EnsureSky(*Play.World));
	return true;
}

#endif
