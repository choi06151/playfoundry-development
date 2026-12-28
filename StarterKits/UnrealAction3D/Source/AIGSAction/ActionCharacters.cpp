#include "ActionCharacters.h"

#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/ExponentialHeightFogComponent.h"
#include "Components/SkyAtmosphereComponent.h"
#include "Components/SkyLightComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/ExponentialHeightFog.h"
#include "Engine/SkyLight.h"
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
#include "Misc/CommandLine.h"
#include "Misc/FileHelper.h"
#include "Misc/Parse.h"
#include "UObject/ConstructorHelpers.h"
#include "UnrealClient.h"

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

void AEnemyCharacter::MakeBoss()
{
	SetActorScale3D(FVector(1.6f));
	Health->MaxHealth = 400.f;
	Health->Revive();
	Damage = 20.f;
	Reach = 230.f;
	WindupSeconds = 0.8f;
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
	bNoticed = bNoticed || SightRange <= 0.f || FVector::Dist(P->GetActorLocation(), GetActorLocation()) <= SightRange || Health->GetHealth() < Health->MaxHealth;
	if (!bNoticed)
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

TArray<FActionMarker> AActionGameMode::TakeMarkers(UWorld& World)
{
	TArray<FActionMarker> Out;
	for (TActorIterator<AActor> It(&World); It; ++It)
	{
		const bool bBoss = It->ActorHasTag(TEXT("boss"));
		if (!It->ActorHasTag(TEXT("worldstudio")) || !(bBoss || It->ActorHasTag(TEXT("enemy"))))
		{
			continue;
		}
		Out.Add({It->GetActorLocation(), It->GetActorRotation(), bBoss});
		It->SetActorHiddenInGame(true);
		It->SetActorEnableCollision(false);
	}
	return Out;
}

bool AActionGameMode::EnsureSky(UWorld& World)
{
	if (TActorIterator<ASkyAtmosphere>(&World))
	{
		return false;
	}
	World.SpawnActor<ASkyAtmosphere>();
	if (!TActorIterator<AExponentialHeightFog>(&World))
	{
		World.SpawnActor<AExponentialHeightFog>()->GetComponent()->SetVolumetricFog(true);
	}
	TActorIterator<ASkyLight> Found(&World);
	USkyLightComponent* Light = (Found ? *Found : World.SpawnActor<ASkyLight>())->GetLightComponent();
	Light->SetMobility(EComponentMobility::Movable);
	Light->SetRealTimeCaptureEnabled(true);
	return true;
}

void AActionGameMode::BeginPlay()
{
	Super::BeginPlay();
	EnsureSky(*GetWorld());
	Markers = TakeMarkers(*GetWorld());
	FParse::Value(FCommandLine::Get(), TEXT("AIGSShot="), ShotFile);
	FParse::Value(FCommandLine::Get(), TEXT("AIGSShotAt="), ShotAt);
	FString List;
	if (FParse::Value(FCommandLine::Get(), TEXT("AIGSViews="), List, false))
	{
		List.ParseIntoArray(Views, TEXT(";"));
	}
}

bool AActionGameMode::NextView()
{
	APlayerController* PC = UGameplayStatics::GetPlayerController(this, 0);
	if (!PC)
	{
		return false;
	}
	if (Views.IsEmpty())
	{
		if (ViewCamera)
		{
			if (PC->GetPawn())
			{
				PC->GetPawn()->SetActorHiddenInGame(false);
				PC->SetViewTarget(PC->GetPawn());
			}
			ViewCamera->Destroy();
			ViewCamera = nullptr;
		}
		ViewName.Reset();
		return false;
	}
	TArray<FString> V;
	Views[0].ParseIntoArray(V, TEXT(","));
	Views.RemoveAt(0);
	if (V.Num() != 8)
	{
		return NextView();
	}
	auto At = [&V](int32 I) { return FVector(FCString::Atof(*V[I]), FCString::Atof(*V[I + 1]), FCString::Atof(*V[I + 2])); };
	if (!ViewCamera)
	{
		ViewCamera = GetWorld()->SpawnActor<ACameraActor>();
	}
	ViewCamera->SetActorLocationAndRotation(At(1), (At(4) - At(1)).Rotation());
	ViewCamera->GetCameraComponent()->SetFieldOfView(FCString::Atof(*V[7]));
	ViewCamera->GetCameraComponent()->SetConstraintAspectRatio(false);
	PC->SetViewTarget(ViewCamera);
	if (PC->GetPawn())
	{
		PC->GetPawn()->SetActorHiddenInGame(true);
	}
	ViewName = V[0];
	return true;
}

void AActionGameMode::Observe(float DeltaTime)
{
	if (ShotFile.IsEmpty())
	{
		return;
	}
	if (Watched == 0.f)
	{
		NextView();
	}
	if (ViewName == TEXT("-"))	// the picture of the last view was taken in the frame before
	{
		if (--Frames < -4)
		{
			Watched = 0.f;
			Frames = 0;
			NextView();
			Watched = 0.001f;
		}
		return;
	}
	Watched += DeltaTime;
	Frames += Watched > 2.f;	// the first seconds still load
	if (Watched < ShotAt)
	{
		return;
	}
	if (!ViewName.IsEmpty())
	{
		ViewReport += FString::Printf(TEXT("%s\"%s\": %.1f"), ViewReport.IsEmpty() ? TEXT("") : TEXT(", "), *ViewName, Frames / FMath::Max(Watched - 2.f, 0.01f));
		FScreenshotRequest::RequestScreenshot(FPaths::GetPath(ShotFile) / FPaths::GetBaseFilename(ShotFile) + TEXT("_") + ViewName + TEXT(".png"), false, false);
		ViewName = TEXT("-");
		Watched = ShotAt;
		Frames = -1;
		return;
	}
	const APawn* P = UGameplayStatics::GetPlayerPawn(this, 0);
	const FString Report = FString::Printf(TEXT("{\"map\": \"%s\", \"fps\": %.1f, \"frames\": %d, \"enemies\": %d, \"markers\": %d, \"player\": %s, \"player_z_cm\": %.0f, \"views_fps\": {%s}}"),
		*GetWorld()->GetMapName(), Frames / FMath::Max(Watched - 2.f, 0.01f), Frames, Alive(), Markers.Num(), P ? TEXT("true") : TEXT("false"), P ? P->GetActorLocation().Z : 0.f, *ViewReport);
	FFileHelper::SaveStringToFile(Report, *FPaths::ChangeExtension(ShotFile, TEXT("json")), FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
	FScreenshotRequest::RequestScreenshot(ShotFile, true, false);
	ShotFile.Reset();
}

AEnemyCharacter* AActionGameMode::SpawnEnemy(const FVector& At, const FRotator& Facing, APlayerCharacter* Player)
{
	FActorSpawnParameters S;
	S.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
	AEnemyCharacter* E = GetWorld()->SpawnActor<AEnemyCharacter>(At, Facing, S);
	if (E)
	{
		E->Target = Player;
	}
	return E;
}

void AActionGameMode::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	Observe(DeltaTime);
	APlayerCharacter* P = Cast<APlayerCharacter>(UGameplayStatics::GetPlayerPawn(this, 0));
	if (!P || P->Health->IsDead() || Alive() > 0)
	{
		return;
	}
	if (Markers.Num() > 0)
	{
		if (Wave++ > 0)
		{
			return;	// the level is cleared
		}
		for (const FActionMarker& M : Markers)
		{
			if (AEnemyCharacter* E = SpawnEnemy(M.At + FVector(0.f, 0.f, 100.f), M.Facing, P))
			{
				E->SightRange = 2000.f;
				if (M.bBoss) E->MakeBoss();
			}
		}
		return;
	}
	const int32 Count = FMath::Min(2 + ++Wave, 10);
	for (int32 I = 0; I < Count; ++I)
	{
		const FVector Offset = FRotator(0.f, 360.f * I / Count, 0.f).RotateVector(FVector(900.f, 0.f, 0.f));
		SpawnEnemy(P->GetActorLocation() + Offset, (-Offset).Rotation(), P);
	}
}
