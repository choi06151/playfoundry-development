#pragma once

#include "Components/ActorComponent.h"
#include "CoreMinimal.h"
#include "AIGSHealthComponent.generated.h"

UENUM(BlueprintType)
enum class EAIGSHitOutcome : uint8 { Damaged, Killed, Ignored };

DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(FAIGSHitTaken, float, Damage, AActor*, Causer);
DECLARE_DYNAMIC_MULTICAST_DELEGATE_OneParam(FAIGSDied, AActor*, Causer);

/** Health with teams, invincibility and one death event. Unreal keeps no global damage manager here: whoever hits calls Take(). */
UCLASS(ClassGroup = (AIGS), meta = (BlueprintSpawnableComponent))
class AIGSFOUNDATION_API UAIGSHealthComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	UAIGSHealthComponent();

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Health", meta = (ClampMin = "1"))
	float MaxHealth = 100.f;

	/** Hits of the same team are ignored. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Health")
	int32 Team = 0;

	UPROPERTY(BlueprintAssignable, Category = "Health")
	FAIGSHitTaken OnHitTaken;

	/** Fires once per life. */
	UPROPERTY(BlueprintAssignable, Category = "Health")
	FAIGSDied OnDied;

	UFUNCTION(BlueprintCallable, Category = "Health")
	EAIGSHitOutcome Take(float Damage, int32 FromTeam, AActor* Causer);

	/** A longer invincibility is never cut short by a shorter one. */
	UFUNCTION(BlueprintCallable, Category = "Health")
	void MakeInvincible(float Seconds);

	/** Runs down invincibility. The component's tick calls this; tests call it without a world. */
	void Advance(float Seconds);

	UFUNCTION(BlueprintCallable, Category = "Health")
	void Revive();

	UFUNCTION(BlueprintPure, Category = "Health")
	float GetHealth() const { return Health; }

	UFUNCTION(BlueprintPure, Category = "Health")
	bool IsDead() const { return Health <= 0.f; }

	virtual void InitializeComponent() override;
	virtual void TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction) override;

private:
	float Health = 0.f;
	float Invincible = 0.f;
};

/** A melee swing: every target is hit at most once until Begin() is called again. */
USTRUCT()
struct AIGSFOUNDATION_API FAIGSMeleeSwing
{
	GENERATED_BODY()

	void Begin() { Done.Reset(); }
	int32 Sweep(const UWorld& World, const FVector& Center, float Radius, float Damage, int32 Team, AActor* Causer);

private:
	TSet<TWeakObjectPtr<AActor>> Done;
};
