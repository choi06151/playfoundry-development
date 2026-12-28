#pragma once

#include "AIGSHealthComponent.h"
#include "CoreMinimal.h"
#include "GameFramework/Character.h"
#include "GameFramework/GameModeBase.h"
#include "ActionCharacters.generated.h"

class ACameraActor;
class UInputAction;
class UInputMappingContext;
struct FInputActionValue;

/** Third-person player. Input assets are made in code, so the kit works without content. */
UCLASS()
class AIGSACTION_API APlayerCharacter : public ACharacter
{
	GENERATED_BODY()

public:
	APlayerCharacter();

	UPROPERTY(EditAnywhere, Category = "Combat") float AttackDamage = 20.f;
	UPROPERTY(EditAnywhere, Category = "Combat") float AttackSeconds = 0.15f;
	UPROPERTY(EditAnywhere, Category = "Combat") float AttackReach = 110.f;
	UPROPERTY(EditAnywhere, Category = "Combat") float AttackRadius = 90.f;
	UPROPERTY(EditAnywhere, Category = "Movement") float DashSpeed = 2200.f;
	UPROPERTY(EditAnywhere, Category = "Movement") float DashCooldown = 0.8f;
	UPROPERTY(EditAnywhere, Category = "Movement") float DashInvincibility = 0.25f;

	/** World direction, length 0..1. The input and tests both come through here. */
	void Move(const FVector& Direction);
	bool Attack();
	bool Dash();

	UPROPERTY(VisibleAnywhere, Category = "Combat") TObjectPtr<UAIGSHealthComponent> Health;

	virtual void Tick(float DeltaTime) override;
	virtual void SetupPlayerInputComponent(UInputComponent* Input) override;

protected:
	virtual void PawnClientRestart() override;

private:
	void OnMove(const FInputActionValue& Value);
	void OnLook(const FInputActionValue& Value);
	void OnAttack() { Attack(); }
	void OnDash() { Dash(); }

	UPROPERTY() TObjectPtr<UInputMappingContext> Mapping;
	UPROPERTY() TObjectPtr<UInputAction> MoveAction;
	UPROPERTY() TObjectPtr<UInputAction> LookAction;
	UPROPERTY() TObjectPtr<UInputAction> AttackAction;
	UPROPERTY() TObjectPtr<UInputAction> DashAction;
	UPROPERTY() TObjectPtr<UInputAction> JumpAction;

	FAIGSMeleeSwing Swing;
	float SwingLeft = 0.f;
	float DashWait = 0.f;
};

/** Walks to the player and strikes after a wind-up. */
UCLASS()
class AIGSACTION_API AEnemyCharacter : public ACharacter
{
	GENERATED_BODY()

public:
	AEnemyCharacter();

	UPROPERTY(EditAnywhere, Category = "Combat") float Damage = 8.f;
	UPROPERTY(EditAnywhere, Category = "Combat") float Reach = 170.f;
	UPROPERTY(EditAnywhere, Category = "Combat") float WindupSeconds = 0.5f;
	UPROPERTY(EditAnywhere, Category = "Combat") float RecoverSeconds = 0.8f;
	/** Starts the chase only when the player is this near. 0: always. */
	UPROPERTY(EditAnywhere, Category = "Combat") float SightRange = 0.f;

	/** A larger, tougher stand-in at the boss marker of a level. Real boss rules come from the design. */
	void MakeBoss();

	UPROPERTY(VisibleAnywhere, Category = "Combat") TObjectPtr<UAIGSHealthComponent> Health;
	UPROPERTY() TWeakObjectPtr<APlayerCharacter> Target;

	virtual void Tick(float DeltaTime) override;

protected:
	virtual void BeginPlay() override;

private:
	UFUNCTION() void HandleDied(AActor* Causer);
	FAIGSMeleeSwing Swing;
	float Windup = -1.f;
	float Recover = 0.f;
	bool bNoticed = false;
};

/** An enemy position that World Studio put into the level. */
struct FActionMarker
{
	FVector At = FVector::ZeroVector;
	FRotator Facing = FRotator::ZeroRotator;
	bool bBoss = false;
};

/** A level with World Studio markers gets its enemies there, once. Any other level gets waves around the player. */
UCLASS()
class AIGSACTION_API AActionGameMode : public AGameModeBase
{
	GENERATED_BODY()

public:
	AActionGameMode();
	int32 Wave = 0;
	int32 Alive() const;
	virtual void Tick(float DeltaTime) override;

	/** Reads the enemy and boss markers of a World Studio level and hides their proxy shapes. */
	static TArray<FActionMarker> TakeMarkers(UWorld& World);

	/** A level without an atmosphere gets a sky, fog and a sky light that follows them. A level that brings its own is left alone. */
	static bool EnsureSky(UWorld& World);

protected:
	virtual void BeginPlay() override;

private:
	AEnemyCharacter* SpawnEnemy(const FVector& At, const FRotator& Facing, APlayerCharacter* Player);
	void Observe(float DeltaTime);
	bool NextView();

	TArray<FActionMarker> Markers;

	/** -AIGSShot="file.png" [-AIGSShotAt=6]: takes a picture and writes file.json with what the build measured.
	 *  -AIGSViews="name,x,y,z,tox,toy,toz,fov;...": before that, pictures file_name.png from fixed cameras, in centimetres. */
	FString ShotFile;
	float ShotAt = 6.f;
	float Watched = 0.f;
	int32 Frames = 0;
	TArray<FString> Views;
	FString ViewReport;
	FString ViewName;
	UPROPERTY() TObjectPtr<ACameraActor> ViewCamera;
};
