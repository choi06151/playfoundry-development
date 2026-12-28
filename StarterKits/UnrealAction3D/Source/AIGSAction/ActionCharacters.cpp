#include "ActionCharacters.h"

#include "Camera/CameraComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/StaticMeshComponent.h"
#include "EngineUtils.h"
#include "EnhancedInputComponent.h"
#include "EnhancedInputSubsystems.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/SpringArmComponent.h"
#include "InputAction.h"
#include "InputMappingContext.h"
#include "InputModifiers.h"
#include "Kismet/GameplayStatics.h"
#include "UObject/ConstructorHelpers.h"

namespace
{
	/** A visible stand-in until Art Studio delivers a character. */
	void AddBody(ACharacter& C, const TCHAR* Name)
	{
		static ConstructorHelpers::FObjectFinder<UStaticMesh> Shape(TEXT("/Engine/BasicShapes/Cylinder.Cylinder"));
		UStaticMeshComponent* Body = C.CreateDefaultSubobject<UStaticMeshComponent>(Name);
		Body->SetupAttachment(C.GetCapsuleComponent());
		Body->SetStaticMesh(Shape.Object);
		Body->SetRelativeScale3D(FVector(0.7f, 0.7f, 1.7f));
		Body->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	}
}

APlayerCharacter::APlayerCharacter()
{
	PrimaryActorTick.bCanEverTick = true;
	bUseControllerRotationYaw = false;
	GetCharacterMovement()->bOrientRotationToMovement = true;
	GetCharacterMovement()->RotationRate = FRotator(0.f, 720.f, 0.f);
	GetCharacterMovement()->MaxWalkSpeed = 550.f;
	Health = CreateDefaultSubobject<UAIGSHealthComponent>(TEXT("Health"));
	Health->Team = 1;
	AddBody(*this, TEXT("Body"));
	USpringArmComponent* Arm = CreateDefaultSubobject<USpringArmComponent>(TEXT("CameraArm"));
	Arm->SetupAttachment(RootComponent);
	Arm->TargetArmLength = 600.f;
	Arm->bUsePawnControlRotation = true;
	CreateDefaultSubobject<UCameraComponent>(TEXT("Camera"))->SetupAttachment(Arm);
}

void APlayerCharacter::PawnClientRestart()
{
	Super::PawnClientRestart();
	const APlayerController* PC = Cast<APlayerController>(Controller);
	if (!PC || !PC->GetLocalPlayer() || !Mapping)
	{
		return;
	}
	if (UEnhancedInputLocalPlayerSubsystem* S = PC->GetLocalPlayer()->GetSubsystem<UEnhancedInputLocalPlayerSubsystem>())
	{
		S->ClearAllMappings();
		S->AddMappingContext(Mapping, 0);
	}
}

void APlayerCharacter::SetupPlayerInputComponent(UInputComponent* Input)
{
	Super::SetupPlayerInputComponent(Input);
	auto Make = [this](const TCHAR* Name, EInputActionValueType Type)
	{
		UInputAction* A = NewObject<UInputAction>(this, Name);
		A->ValueType = Type;
		return A;
	};
	Mapping = NewObject<UInputMappingContext>(this);
	MoveAction = Make(TEXT("Move"), EInputActionValueType::Axis2D);
	LookAction = Make(TEXT("Look"), EInputActionValueType::Axis2D);
	AttackAction = Make(TEXT("Attack"), EInputActionValueType::Boolean);
	DashAction = Make(TEXT("Dash"), EInputActionValueType::Boolean);
	JumpAction = Make(TEXT("Jump"), EInputActionValueType::Boolean);
	auto Key = [this](FKey K, bool bForward, bool bNegative)
	{
		FEnhancedActionKeyMapping& M = Mapping->MapKey(MoveAction, K);
		if (bForward) M.Modifiers.Add(NewObject<UInputModifierSwizzleAxis>(Mapping));
		if (bNegative) M.Modifiers.Add(NewObject<UInputModifierNegate>(Mapping));
	};
	Key(EKeys::W, true, false);
	Key(EKeys::S, true, true);
	Key(EKeys::D, false, false);
	Key(EKeys::A, false, true);
	Mapping->MapKey(MoveAction, EKeys::Gamepad_Left2D);
	Mapping->MapKey(LookAction, EKeys::Mouse2D);
	Mapping->MapKey(AttackAction, EKeys::LeftMouseButton);
	Mapping->MapKey(AttackAction, EKeys::Gamepad_FaceButton_Left);
	Mapping->MapKey(DashAction, EKeys::LeftShift);
	Mapping->MapKey(DashAction, EKeys::Gamepad_FaceButton_Right);
	Mapping->MapKey(JumpAction, EKeys::SpaceBar);
	Mapping->MapKey(JumpAction, EKeys::Gamepad_FaceButton_Bottom);

	UEnhancedInputComponent* E = CastChecked<UEnhancedInputComponent>(Input);
	E->BindAction(MoveAction, ETriggerEvent::Triggered, this, &APlayerCharacter::OnMove);
	E->BindAction(LookAction, ETriggerEvent::Triggered, this, &APlayerCharacter::OnLook);
	E->BindAction(AttackAction, ETriggerEvent::Started, this, &APlayerCharacter::OnAttack);
	E->BindAction(DashAction, ETriggerEvent::Started, this, &APlayerCharacter::OnDash);
	E->BindAction(JumpAction, ETriggerEvent::Started, this, &ACharacter::Jump);
	E->BindAction(JumpAction, ETriggerEvent::Completed, this, &ACharacter::StopJumping);
}

void APlayerCharacter::OnMove(const FInputActionValue& Value)
{
	const FVector2D V = Value.Get<FVector2D>();
	const FRotator Yaw(0.f, GetControlRotation().Yaw, 0.f);
	Move(Yaw.RotateVector(FVector(V.Y, V.X, 0.f)));
}

void APlayerCharacter::OnLook(const FInputActionValue& Value)
{
	const FVector2D V = Value.Get<FVector2D>();
	AddControllerYawInput(V.X);
	AddControllerPitchInput(-V.Y);
}

void APlayerCharacter::Move(const FVector& Direction)
{
	if (!Health->IsDead())
	{
		AddMovementInput(Direction.GetClampedToMaxSize(1.f));
	}
}

bool APlayerCharacter::Attack()
{
	if (Health->IsDead() || SwingLeft > 0.f)
	{
		return false;
	}
	SwingLeft = AttackSeconds;
	Swing.Begin();
	return true;
}

bool APlayerCharacter::Dash()
{
	if (Health->IsDead() || DashWait > 0.f)
	{
		return false;
	}
	const FVector Wanted = GetLastMovementInputVector().GetSafeNormal2D();
	DashWait = DashCooldown;
	Health->MakeInvincible(DashInvincibility);
	LaunchCharacter((Wanted.IsNearlyZero() ? GetActorForwardVector() : Wanted) * DashSpeed, true, false);
	return true;
}

void APlayerCharacter::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	DashWait -= DeltaTime;
	if (SwingLeft > 0.f)
	{
		SwingLeft -= DeltaTime;
		Swing.Sweep(*GetWorld(), GetActorLocation() + GetActorForwardVector() * AttackReach, AttackRadius, AttackDamage, Health->Team, this);
	}
}

AEnemyCharacter::AEnemyCharacter()
{
	PrimaryActorTick.bCanEverTick = true;
	AutoPossessAI = EAutoPossessAI::Disabled;
	GetCharacterMovement()->MaxWalkSpeed = 300.f;
	GetCharacterMovement()->bRunPhysicsWithNoController = true;
	GetCharacterMovement()->bOrientRotationToMovement = true;
	Health = CreateDefaultSubobject<UAIGSHealthComponent>(TEXT("Health"));
	Health->Team = 2;
	Health->MaxHealth = 40.f;
	AddBody(*this, TEXT("Body"));
}

void AEnemyCharacter::BeginPlay()
{
	Super::BeginPlay();
	Health->OnDied.AddDynamic(this, &AEnemyCharacter::HandleDied);
}

void AEnemyCharacter::HandleDied(AActor*)
{
	Destroy();
}

void AEnemyCharacter::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	APlayerCharacter* P = Target.Get();
	if (!P || P->Health->IsDead())
	{
		return;
	}
	Recover -= DeltaTime;
	if (Windup >= 0.f)
	{
		Windup -= DeltaTime;
		if (Windup < 0.f)
		{
			Swing.Begin();
			Swing.Sweep(*GetWorld(), GetActorLocation() + GetActorForwardVector() * 100.f, 90.f, Damage, Health->Team, this);
			Recover = RecoverSeconds;
		}
		return;
	}
	const FVector To = P->GetActorLocation() - GetActorLocation();
	if (To.Size2D() > Reach)
	{
		AddMovementInput(To.GetSafeNormal2D(), 1.f, true);
	}
	else if (Recover <= 0.f)
	{
		SetActorRotation(To.GetSafeNormal2D().Rotation());
		Windup = WindupSeconds;
	}
}

AActionGameMode::AActionGameMode()
{
	PrimaryActorTick.bCanEverTick = true;
	DefaultPawnClass = APlayerCharacter::StaticClass();
}

int32 AActionGameMode::Alive() const
{
	int32 N = 0;
	for (TActorIterator<AEnemyCharacter> It(GetWorld()); It; ++It)
	{
		N += !It->Health->IsDead();
	}
	return N;
}

void AActionGameMode::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	APlayerCharacter* P = Cast<APlayerCharacter>(UGameplayStatics::GetPlayerPawn(this, 0));
	if (!P || P->Health->IsDead() || Alive() > 0)
	{
		return;
	}
	const int32 Count = FMath::Min(2 + ++Wave, 10);
	for (int32 I = 0; I < Count; ++I)
	{
		const FVector Offset = FRotator(0.f, 360.f * I / Count, 0.f).RotateVector(FVector(900.f, 0.f, 0.f));
		FActorSpawnParameters S;
		S.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
		if (AEnemyCharacter* E = GetWorld()->SpawnActor<AEnemyCharacter>(P->GetActorLocation() + Offset, (-Offset).Rotation(), S))
		{
			E->Target = P;
		}
	}
}
