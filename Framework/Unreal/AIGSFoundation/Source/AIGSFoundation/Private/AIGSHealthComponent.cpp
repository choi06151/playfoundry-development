#include "AIGSHealthComponent.h"

#include "CollisionQueryParams.h"
#include "CollisionShape.h"
#include "Engine/OverlapResult.h"
#include "Engine/World.h"
#include "GameFramework/Actor.h"

UAIGSHealthComponent::UAIGSHealthComponent()
{
	bWantsInitializeComponent = true;
	PrimaryComponentTick.bCanEverTick = true;
	PrimaryComponentTick.bStartWithTickEnabled = false; // ticks only while invincible
}

void UAIGSHealthComponent::InitializeComponent()
{
	Super::InitializeComponent();
	Health = MaxHealth;
}

EAIGSHitOutcome UAIGSHealthComponent::Take(float Damage, int32 FromTeam, AActor* Causer)
{
	if (IsDead() || Invincible > 0.f || FromTeam == Team || !(Damage > 0.f))
	{
		return EAIGSHitOutcome::Ignored;
	}
	Health = FMath::Max(0.f, Health - Damage);
	OnHitTaken.Broadcast(Damage, Causer);
	if (!IsDead())
	{
		return EAIGSHitOutcome::Damaged;
	}
	OnDied.Broadcast(Causer);
	return EAIGSHitOutcome::Killed;
}

void UAIGSHealthComponent::MakeInvincible(float Seconds)
{
	Invincible = FMath::Max(Invincible, Seconds);
	SetComponentTickEnabled(Invincible > 0.f);
}

void UAIGSHealthComponent::Revive()
{
	Health = MaxHealth;
	Invincible = 0.f;
}

void UAIGSHealthComponent::TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction)
{
	Super::TickComponent(DeltaTime, TickType, ThisTickFunction);
	Advance(DeltaTime);
}

void UAIGSHealthComponent::Advance(float Seconds)
{
	Invincible -= Seconds;
	if (Invincible <= 0.f)
	{
		SetComponentTickEnabled(false);
	}
}

int32 FAIGSMeleeSwing::Sweep(const UWorld& World, const FVector& Center, float Radius, float Damage, int32 Team, AActor* Causer)
{
	TArray<FOverlapResult> Found;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(AIGSMelee), false, Causer);
	World.OverlapMultiByObjectType(Found, Center, FQuat::Identity, FCollisionObjectQueryParams(ECC_Pawn), FCollisionShape::MakeSphere(Radius), Params);
	int32 Landed = 0;
	for (const FOverlapResult& R : Found)
	{
		AActor* Target = R.GetActor();
		if (!Target || Done.Contains(Target))
		{
			continue;
		}
		if (UAIGSHealthComponent* H = Target->FindComponentByClass<UAIGSHealthComponent>())
		{
			Done.Add(Target);
			Landed += H->Take(Damage, Team, Causer) != EAIGSHitOutcome::Ignored;
		}
	}
	return Landed;
}
