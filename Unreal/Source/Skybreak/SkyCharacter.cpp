#include "SkyCharacter.h"

#include "SkyMatch.h"
#include "Camera/CameraComponent.h"
#include "CollisionQueryParams.h"
#include "Components/AudioComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/InputComponent.h"
#include "Components/PrimitiveComponent.h"
#include "Components/SceneComponent.h"
#include "Components/SkeletalMeshComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/DamageEvents.h"
#include "Engine/StaticMesh.h"
#include "Engine/World.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/Controller.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "Materials/MaterialInterface.h"
#include "Net/UnrealNetwork.h"
#include "Sound/SoundWaveProcedural.h"
#include "UObject/ConstructorHelpers.h"

namespace SkyArms
{
    struct FWeapon
    {
        int32 Capacity, Stock, Refill, Pellets;
        float Interval, Reload, Damage, HipCone, AimCone, Range, FullDamageRange;
    };

    constexpr FWeapon Guns[] = {
        {30, 90, 6, 1, .105f, 1.55f, 23.f, .85f, .15f, 8200.f, 3000.f},
        { 6, 24, 2, 9, .800f, 2.10f, 15.f, 4.2f, 3.15f, 2900.f, 800.f}
    };
    constexpr float Draw = .32f;
    enum EFinish { Navy, Alloy, Ivory, Orange, Cyan, Rubber, Hot, Visor };
    enum ECue { Rifle, Shotgun, Latch, Hit, Kill, Hurt };
}

ASkyCharacter::ASkyCharacter()
{
    PrimaryActorTick.bCanEverTick = true;
    bReplicates = true;
    SetReplicateMovement(true);
    bUseControllerRotationYaw = true;
    bUseControllerRotationPitch = false;
    AutoPossessAI = EAutoPossessAI::Disabled;
    GetCapsuleComponent()->InitCapsuleSize(36.f, 92.f);
    GetCapsuleComponent()->SetCollisionResponseToChannel(ECC_Visibility, ECR_Block);
    GetMesh()->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    GetMesh()->SetRelativeTransform(FTransform::Identity);
    BaseEyeHeight = 68.f;
    CrouchedEyeHeight = 40.f;
    UCharacterMovementComponent* Move = GetCharacterMovement();
    Move->bOrientRotationToMovement = false;
    Move->MaxWalkSpeed = 780.f;
    Move->MaxWalkSpeedCrouched = 310.f;
    Move->MaxAcceleration = 4800.f;
    Move->BrakingDecelerationWalking = 3500.f;
    Move->GroundFriction = 7.f;
    Move->AirControl = .40f;
    Move->JumpZVelocity = 525.f;
    Move->GravityScale = 1.35f;
    Move->GetNavAgentPropertiesRef().bCanCrouch = true;
    Move->SetCrouchedHalfHeight(60.f);

    Camera = CreateDefaultSubobject<UCameraComponent>(TEXT("SkyEye"));
    Camera->SetupAttachment(GetCapsuleComponent());
    Camera->SetRelativeLocation(FVector(0, 0, BaseEyeHeight));
    Camera->bUsePawnControlRotation = true;
    Camera->FieldOfView = 96.f;
    Camera->bEnableFirstPersonScale = true;
    Camera->FirstPersonScale = .36f;
    Camera->bEnableFirstPersonFieldOfView = true;
    Camera->FirstPersonFieldOfView = 79.f;

    // Hard references keep the built-in shapes and their tint material in the cook.
    static ConstructorHelpers::FObjectFinder<UStaticMesh> CubeAsset(TEXT("/Engine/BasicShapes/Cube.Cube"));
    static ConstructorHelpers::FObjectFinder<UStaticMesh> SphereAsset(TEXT("/Engine/BasicShapes/Sphere.Sphere"));
    static ConstructorHelpers::FObjectFinder<UStaticMesh> CylinderAsset(TEXT("/Engine/BasicShapes/Cylinder.Cylinder"));
    static ConstructorHelpers::FObjectFinder<UMaterialInterface> PaintAsset(TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial"));
    Block = CubeAsset.Object;
    Round = SphereAsset.Object;
    Tube = CylinderAsset.Object;
    Paint = PaintAsset.Object;
}

void ASkyCharacter::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
    Super::GetLifetimeReplicatedProps(OutLifetimeProps);
    DOREPLIFETIME(ASkyCharacter, Health);
    DOREPLIFETIME(ASkyCharacter, WeaponIndex);
    DOREPLIFETIME(ASkyCharacter, bReloading);
    DOREPLIFETIME(ASkyCharacter, bAiming);
    DOREPLIFETIME_CONDITION(ASkyCharacter, Ammo, COND_OwnerOnly);
    DOREPLIFETIME_CONDITION(ASkyCharacter, Reserve, COND_OwnerOnly);
}

void ASkyCharacter::BeginPlay()
{
    Super::BeginPlay();
    if (!IsNetMode(NM_DedicatedServer))
    {
        BuildSuit();
        UpdateVisuals(0.f);
    }
    if (Health <= 0)
    {
        ApplyDeath();
    }
}

void ASkyCharacter::SetupPlayerInputComponent(UInputComponent* PlayerInputComponent)
{
    Super::SetupPlayerInputComponent(PlayerInputComponent);
    PlayerInputComponent->BindAxis("SkyForward", this, &ASkyCharacter::Forward);
    PlayerInputComponent->BindAxis("SkyStrafe", this, &ASkyCharacter::Strafe);
    PlayerInputComponent->BindAxis("SkyTurn", this, &ASkyCharacter::Turn);
    PlayerInputComponent->BindAxis("SkyLook", this, &ASkyCharacter::Look);
    PlayerInputComponent->BindAction("SkyJump", IE_Pressed, this, &ASkyCharacter::PressJump);
    PlayerInputComponent->BindAction("SkyJump", IE_Released, this, &ASkyCharacter::ReleaseJump);
    PlayerInputComponent->BindAction("SkyCrouch", IE_Pressed, this, &ASkyCharacter::PressCrouch);
    PlayerInputComponent->BindAction("SkyCrouch", IE_Released, this, &ASkyCharacter::ReleaseCrouch);
    PlayerInputComponent->BindAction("SkySprint", IE_Pressed, this, &ASkyCharacter::PressSprint);
    PlayerInputComponent->BindAction("SkySprint", IE_Released, this, &ASkyCharacter::ReleaseSprint);
    PlayerInputComponent->BindAction("SkyFire", IE_Pressed, this, &ASkyCharacter::PressFire);
    PlayerInputComponent->BindAction("SkyFire", IE_Released, this, &ASkyCharacter::ReleaseFire);
    PlayerInputComponent->BindAction("SkyAim", IE_Pressed, this, &ASkyCharacter::PressAim);
    PlayerInputComponent->BindAction("SkyAim", IE_Released, this, &ASkyCharacter::ReleaseAim);
    PlayerInputComponent->BindAction("SkyReload", IE_Pressed, this, &ASkyCharacter::ServerReload);
    PlayerInputComponent->BindAction("SkyRifle", IE_Pressed, this, &ASkyCharacter::SelectRifle);
    PlayerInputComponent->BindAction("SkyShotgun", IE_Pressed, this, &ASkyCharacter::SelectShotgun);
    PlayerInputComponent->BindAction("SkyCycle", IE_Pressed, this, &ASkyCharacter::CycleWeapon);
}

bool ASkyCharacter::InRound() const
{
    const ASkyGameState* State = GetWorld()->GetGameState<ASkyGameState>();
    return Health > 0 && State && !State->bLobby && !State->bFinished;
}

bool ASkyCharacter::LocalView() const
{
    // A server AI controller is also "local", but must never get a view model.
    return IsPlayerControlled() && IsLocallyControlled();
}

float ASkyCharacter::MoveScale() const
{
    // Feed the normal CMC prediction path. Do not change MaxWalkSpeed mid-move.
    if (bIsCrouched) return 1.f;
    if (bLocalAim && !bReloading) return .48f;
    return bSprint ? 1.f : .76f;
}

void ASkyCharacter::Forward(float Value)
{
    if (Value && InRound()) AddMovementInput(GetActorForwardVector(), Value * MoveScale());
}

void ASkyCharacter::Strafe(float Value)
{
    if (Value && InRound()) AddMovementInput(GetActorRightVector(), Value * MoveScale());
}

void ASkyCharacter::Turn(float Value)
{
    if (Health > 0) AddControllerYawInput(Value * FMath::Lerp(1.f, .64f, AimBlend));
}

void ASkyCharacter::Look(float Value)
{
    if (Health > 0) AddControllerPitchInput(Value * FMath::Lerp(1.f, .64f, AimBlend));
}

void ASkyCharacter::PressJump() { if (InRound()) Jump(); }
void ASkyCharacter::ReleaseJump() { StopJumping(); }
void ASkyCharacter::PressCrouch() { if (InRound()) Crouch(); }
void ASkyCharacter::ReleaseCrouch() { UnCrouch(); }
void ASkyCharacter::PressSprint() { bSprint = true; }
void ASkyCharacter::ReleaseSprint() { bSprint = false; }
void ASkyCharacter::SelectRifle() { ServerEquip(0); }
void ASkyCharacter::SelectShotgun() { ServerEquip(1); }
void ASkyCharacter::CycleWeapon() { ServerEquip(1 - WeaponIndex); }
void ASkyCharacter::PressAim() { bLocalAim = InRound(); ServerAim(bLocalAim); }
void ASkyCharacter::ReleaseAim() { bLocalAim = false; ServerAim(false); }
void ASkyCharacter::ReleaseFire() { bLocalFire = false; ServerTrigger(false); }

void ASkyCharacter::PressFire()
{
    if (!InRound()) return;
    bLocalFire = true;
    const float Now = GetWorld()->GetTimeSeconds();
    if (!HasAuthority() && Ammo > 0 && !bReloading && Now >= LocalNextShot && DrawTime <= 0.f)
    {
        // Predict the first kick only. Ammo, impact, damage and hit confirmation wait for authority.
        Kick(WeaponIndex);
        PredictedUntil = Now + .30f;
    }
    ServerTrigger(true);
}

void ASkyCharacter::UnPossessed()
{
    bTriggerHeld = bWantAim = bLocalAim = bLocalFire = bSprint = false;
    bAiming = false;
    Super::UnPossessed();
}

void ASkyCharacter::ServerTrigger_Implementation(bool bDown)
{
    bTriggerHeld = bDown && IsPlayerControlled() && InRound();
    // Service a press immediately so a tap shorter than one server tick still fires.
    if (bTriggerHeld) TryFire(GetControlRotation().Vector());
}

void ASkyCharacter::ServerAim_Implementation(bool bDown)
{
    bWantAim = bDown && IsPlayerControlled() && InRound();
    bAiming = bWantAim && !bReloading && GetWorld()->GetTimeSeconds() >= EquipReady;
}

void ASkyCharacter::ServerEquip_Implementation(int32 Slot)
{
    if (IsPlayerControlled()) Equip(Slot);
}

void ASkyCharacter::Equip(int32 Slot)
{
    if (!HasAuthority() || (Slot != 0 && Slot != 1) || Slot == WeaponIndex || !InRound()) return;
    const float Now = GetWorld()->GetTimeSeconds();
    if (Now < EquipReady) return;

    bReloading = bAiming = false;
    EquipReady = Now + SkyArms::Draw;
    Swap(Ammo, OtherAmmo);
    Swap(Reserve, OtherReserve);
    WeaponIndex = Slot;
    // NextShot is shared: swapping cannot skip a shotgun's recovery.
    ForceNetUpdate();
}

void ASkyCharacter::ServerReload_Implementation()
{
    if (IsPlayerControlled()) StartReload();
}

void ASkyCharacter::StartReload()
{
    const SkyArms::FWeapon& Gun = SkyArms::Guns[WeaponIndex];
    const float Now = GetWorld()->GetTimeSeconds();
    if (!HasAuthority() || !InRound() || bReloading || Now < EquipReady ||
        Ammo >= Gun.Capacity || Reserve <= 0) return;

    bReloading = true;
    bAiming = false;
    ReloadEnd = Now + Gun.Reload;
    ForceNetUpdate();
}

void ASkyCharacter::BotReload()
{
    if (HasAuthority() && GetController() && !IsPlayerControlled()) StartReload();
}

void ASkyCharacter::BotFireAt(const FVector& Target)
{
    if (!HasAuthority() || !GetController() || IsPlayerControlled() || Target.ContainsNaN()) return;
    const FVector Offset = Target - GetPawnViewLocation();
    const int32 Before = Ammo;
    TryFire(Offset.GetSafeNormal());
    if (Ammo == Before) return;

    // Change range bands after the current shot, preserving the bot controller's burst timing.
    if (Offset.SizeSquared() < FMath::Square(WeaponIndex ? 1100.f : 675.f))
    {
        BotCloseUntil = GetWorld()->GetTimeSeconds() + 2.5f;
        if (WeaponIndex == 0 && OtherAmmo > 0) Equip(1);
    }
    else if (WeaponIndex == 1)
    {
        Equip(0);
    }
}

void ASkyCharacter::Tick(float DeltaSeconds)
{
    Super::Tick(DeltaSeconds);
    // The HUD can consume releases when it opens the online pause menu.
    if (LocalView() && GetController() && GetController()->IsMoveInputIgnored())
    {
        if (bLocalFire) ReleaseFire();
        if (bLocalAim) ReleaseAim();
        bSprint = false;
        StopJumping();
        UnCrouch();
    }
    if (HasAuthority() && Health > 0)
    {
        if (!InRound())
        {
            bTriggerHeld = bWantAim = bReloading = bAiming = false;
        }
        else if (GetActorLocation().Z < -650.f)
        {
            TakeDamage(Health, FDamageEvent(), nullptr, this);
        }
        else
        {
            Bloom = FMath::Max(0.f, Bloom - 2.2f * DeltaSeconds);
            UpdateCombat(GetWorld()->GetTimeSeconds());
        }
    }
    if (!IsNetMode(NM_DedicatedServer))
    {
        UpdatePulses(DeltaSeconds);
        if (Health > 0) UpdateVisuals(DeltaSeconds);
    }
}

void ASkyCharacter::UpdateCombat(float Now)
{
    // The bot may stop requesting fire altogether when a target leaves shotgun range.
    if (WeaponIndex == 1 && BotCloseUntil > 0.f && Now >= BotCloseUntil &&
        !bReloading && GetController() && !IsPlayerControlled())
    {
        Equip(0);
    }
    const SkyArms::FWeapon& Gun = SkyArms::Guns[WeaponIndex];
    if (Now >= NextSupply)
    {
        // Supply both reserves after a pause in firing. Never fill a magazine directly.
        const SkyArms::FWeapon& Other = SkyArms::Guns[1 - WeaponIndex];
        Reserve = FMath::Min(Gun.Stock, Reserve + Gun.Refill);
        OtherReserve = FMath::Min(Other.Stock, OtherReserve + Other.Refill);
        NextSupply = Now + 2.f;
    }
    if (bReloading && Now >= ReloadEnd)
    {
        const int32 Count = FMath::Min(Gun.Capacity - Ammo, Reserve);
        Ammo += Count;
        Reserve -= Count;
        bReloading = false;
        ForceNetUpdate();
    }
    if (Ammo == 0 && !bReloading && Reserve > 0 && Now >= EquipReady) StartReload();
    bAiming = bWantAim && !bReloading && Now >= EquipReady;
    if (bTriggerHeld && IsPlayerControlled() && Now >= NextShot)
    {
        TryFire(GetControlRotation().Vector());
    }
}

void ASkyCharacter::TryFire(const FVector& Direction)
{
    if (!HasAuthority() || !GetController() || !InRound() || bReloading || Ammo <= 0 ||
        Direction.ContainsNaN() || !Direction.IsNormalized()) return;
    const float Now = GetWorld()->GetTimeSeconds();
    if (Now < NextShot || Now < EquipReady) return;

    const SkyArms::FWeapon& Gun = SkyArms::Guns[WeaponIndex];
    NextShot = Now + Gun.Interval;
    NextSupply = Now + 4.f;
    --Ammo;
    const FVector Eye = GetPawnViewLocation();
    const float Motion = FMath::Clamp(float(GetVelocity().Size2D()) / 780.f, 0.f, 1.f);
    const float Cone = (bAiming ? Gun.AimCone : Gun.HipCone)
        + Motion * (bAiming ? .22f : .65f) + (GetCharacterMovement()->IsFalling() ? 1.6f : 0.f)
        + (WeaponIndex == 0 ? Bloom * (bAiming ? .45f : 1.f) : 0.f);
    Bloom = FMath::Min(1.05f, Bloom + .36f);

    // Resolve the entire spread against the same scene, then apply one damage event per victim.
    FCollisionQueryParams Query(SCENE_QUERY_STAT(SkyWeapon), false, this);
    TMap<ASkyCharacter*, float> Damage;
    TArray<FVector_NetQuantize> Ends;
    Ends.Reserve(Gun.Pellets);
    uint16 ImpactMask = 0;
    for (int32 I = 0; I < Gun.Pellets; ++I)
    {
        const FVector Ray = (Gun.Pellets > 1 && I == 0)
            ? Direction : FMath::VRandCone(Direction, FMath::DegreesToRadians(Cone));
        const FVector End = Eye + Ray * Gun.Range;
        FHitResult Trace;
        const bool bHit = GetWorld()->LineTraceSingleByChannel(Trace, Eye, End, ECC_Visibility, Query);
        Ends.Emplace(bHit ? FVector(Trace.ImpactPoint) : End);
        if (!bHit) continue;
        ImpactMask |= uint16(1u << I);
        ASkyCharacter* Victim = Cast<ASkyCharacter>(Trace.GetActor());
        if (Victim && Victim->Health > 0)
        {
            const float Falloff = FMath::Clamp((Trace.Distance - Gun.FullDamageRange) /
                                                (Gun.Range - Gun.FullDamageRange), 0.f, 1.f);
            const bool bHead = Trace.ImpactPoint.Z >= Victim->GetPawnViewLocation().Z - 9.f;
            const float Critical = bHead ? (WeaponIndex == 0 ? 1.65f : 1.15f) : 1.f;
            Damage.FindOrAdd(Victim) += Gun.Damage * Critical * (1.f - .68f * Falloff);
        }
    }
    MulticastShot(WeaponIndex, Ends, ImpactMask);
    bool bConfirmed = false;
    bool bLethal = false;
    for (const auto& Pair : Damage)
    {
        ASkyCharacter* Victim = Pair.Key;
        if (IsValid(Victim) && Victim->TakeDamage(Pair.Value, FDamageEvent(), GetController(), this) > 0.f)
        {
            bConfirmed = true;
            bLethal |= Victim->Health <= 0;
        }
    }
    if (bConfirmed && IsPlayerControlled()) ClientHit(bLethal);
    ForceNetUpdate();
}

float ASkyCharacter::TakeDamage(float DamageAmount, const FDamageEvent& DamageEvent,
                                AController* EventInstigator, AActor* DamageCauser)
{
    if (!HasAuthority() || !InRound() || !FMath::IsFinite(DamageAmount) || DamageAmount <= 0.f) return 0.f;
    const float Applied = Super::TakeDamage(DamageAmount, DamageEvent, EventInstigator, DamageCauser);
    if (Applied <= 0.f || Health <= 0) return 0.f;
    const int32 Lost = FMath::Min(Health, FMath::Max(1, FMath::RoundToInt(Applied)));
    Health -= Lost;
    OnRep_Health();
    ForceNetUpdate();
    if (Health == 0)
    {
        if (ASkyGameMode* Mode = GetWorld()->GetAuthGameMode<ASkyGameMode>())
        {
            Mode->Eliminated(this, EventInstigator);
        }
    }
    return float(Lost);
}

void ASkyCharacter::OnRep_Health()
{
    Flinch = 1.f;
    if (LocalView()) Sound(SkyArms::Hurt);
    if (Health <= 0) ApplyDeath();
}

void ASkyCharacter::ApplyDeath()
{
    SetActorEnableCollision(false);
    GetCapsuleComponent()->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    GetCharacterMovement()->StopMovementImmediately();
    GetCharacterMovement()->DisableMovement();
    bTriggerHeld = bWantAim = bLocalAim = bLocalFire = false;
    if (HasAuthority()) bAiming = bReloading = false;
    if (ViewRig) ViewRig->SetVisibility(false, true);
    if (Suit) Suit->SetVisibility(false, true);
    if (Suit && !bDead)
    {
        const FVector Center = GetActorLocation() + FVector(0, 0, 14);
        for (int32 I = 0; I < 16; ++I)
        {
            const FVector Dir = FMath::VRand();
            Pulse(Center + Dir * 18, Center + Dir * FMath::FRandRange(48.f, 95.f),
                  2.5f, I % 2 ? SkyArms::Cyan : SkyArms::Hot, .22f);
        }
    }
    bDead = true;
}

void ASkyCharacter::ClientHit_Implementation(bool bLethal)
{
    LastHitTime = GetWorld()->GetTimeSeconds();
    Sound(bLethal ? SkyArms::Kill : SkyArms::Hit);
}

USceneComponent* ASkyCharacter::Joint(USceneComponent* Parent, FVector Offset)
{
    USceneComponent* Node = NewObject<USceneComponent>(this);
    Node->SetupAttachment(Parent);
    Node->SetRelativeLocation(Offset);
    Node->RegisterComponent();
    return Node;
}

UStaticMeshComponent* ASkyCharacter::Part(USceneComponent* Parent, UStaticMesh* Shape, int32 Tint,
                                           FVector Center, FVector Size, FRotator Rotation)
{
    UStaticMeshComponent* Piece = NewObject<UStaticMeshComponent>(this);
    Piece->SetupAttachment(Parent);
    Piece->SetCanEverAffectNavigation(false);
    Piece->SetCollisionEnabled(ECollisionEnabled::NoCollision);
    Piece->SetGenerateOverlapEvents(false);
    Piece->SetStaticMesh(Shape);
    if (Palette.IsValidIndex(Tint)) Piece->SetMaterial(0, Palette[Tint]);
    Piece->SetRelativeTransform(FTransform(Rotation, Center, Size * .01));
    if (Parent == ViewGuns[0] || Parent == ViewGuns[1])
    {
        Piece->SetOnlyOwnerSee(true);
        Piece->SetCastShadow(false);
        Piece->SetFirstPersonPrimitiveType(EFirstPersonPrimitiveType::FirstPerson);
    }
    else if (Parent != GetRootComponent())
    {
        Piece->SetOwnerNoSee(true);
    }
    Piece->RegisterComponent();
    return Piece;
}

void ASkyCharacter::BuildSuit()
{
    using namespace SkyArms;
    const FLinearColor Finishes[] = {
        {.019f,.048f,.10f}, {.13f,.21f,.29f}, {.90f,.86f,.72f}, {1.f,.17f,.018f},
        {.015f,1.6f,2.4f}, {.009f,.014f,.025f}, {4.f,.85f,.09f}, {.015f,.23f,.34f}
    };
    for (const FLinearColor& Finish : Finishes)
    {
        UMaterialInstanceDynamic* MID = Paint ? UMaterialInstanceDynamic::Create(Paint, this) : nullptr;
        if (MID) MID->SetVectorParameterValue(TEXT("Color"), Finish);
        Palette.Add(MID);
    }

    // The built-in mesh tracks the network smoothing offset even without a skeletal asset.
    Suit = Joint(GetMesh(), FVector::ZeroVector);
    Part(Suit, Round, Navy, {0,0,21}, {37,52,65});
    Part(Suit, Block, Rubber, {0,0,-3}, {31,43,14});
    Part(Suit, Block, Orange, {15,0,0}, {5,15,9});
    Part(Suit, Block, Ivory, {8,0,35}, {25,47,27}, FRotator(-9,0,0));
    Part(Suit, Block, Orange, {21,0,36}, {4,37,8}, FRotator(-9,0,0));
    Part(Suit, Block, Navy, {-18,0,29}, {15,37,47});
    Part(Suit, Block, Orange, {-26,0,32}, {4,30,31});
    Part(Suit, Block, Cyan, {-29,0,37}, {2,24,5});
    Part(Suit, Tube, Rubber, {0,0,54}, {26,26,20});
    Part(Suit, Round, Ivory, {0,0,69}, {39,37,41});
    Part(Suit, Round, Navy, {7,0,68}, {33,39,28});
    Part(Suit, Round, Orange, {12,0,69}, {26,37,18});
    Part(Suit, Block, Hot, {24,0,70}, {3,19,4});
    Part(Suit, Block, Orange, {-16,0,70}, {6,23,10});
    for (int32 I = 0; I < 2; ++I)
    {
        const float S = I ? 1.f : -1.f;
        Legs[I] = Joint(Suit, FVector(0, S * 12, -7));
        Part(Legs[I], Round, Navy, {0,0,-20}, {25,22,53});
        Part(Legs[I], Block, Alloy, {-2,0,-56}, {18,17,41});
        Part(Legs[I], Round, Ivory, {7,0,-40}, {20,19,23});
        Part(Legs[I], Block, Rubber, {4,0,-77}, {31,21,15});
        Part(Legs[I], Block, Orange, {1,0,-66}, {21,19,5});
        Part(Suit, Round, Navy, {5,S*27,31}, {24,21,40}, FRotator(-26,0,0));
        Part(Suit, Round, Orange, {1,S*28,44}, {30,24,26});
        Part(Suit, Block, Ivory, {0,S*39,44}, {16,4,9});
    }
    Shoulder = Joint(Suit, FVector(6, 10, 42));
    Part(Shoulder, Round, Alloy, {19,13,-10}, {36,15,16}, FRotator(14,-34,0));
    Part(Shoulder, Round, Navy, {25,-18,-9}, {59,15,16}, FRotator(7,35,0));
    for (int32 I = 0; I < 2; ++I)
    {
        WorldGuns[I] = Joint(Shoulder, FVector(26,0,2));
        BuildGun(WorldGuns[I], I, false);
    }
}

void ASkyCharacter::BuildGun(USceneComponent* Root, int32 Slot, bool bFirstPerson)
{
    using namespace SkyArms;
    const bool bPump = Slot == 1;
    const int32 Shell = bPump ? Orange : Ivory;
    const FRotator AlongX(90,0,0);
    // Common receiver, rail, stock and barrel. The bore is X and the sight line is Z +9.
    Part(Root, Block, Navy, {0,0,0}, {30,8,10});
    Part(Root, Block, Shell, {-3,0,1}, {22,8.6,6});
    Part(Root, Block, Rubber, {-16,0,-1}, {12,7,9});
    Part(Root, Block, Alloy, {6,0,5}, {33,5,1.5});
    Part(Root, Tube, Rubber, {26,0,0}, {4,4,35}, AlongX);
    Part(Root, Tube, Alloy, {42,0,0}, {6,6,7}, AlongX);
    Part(Root, Tube, Orange, {39,0,0}, {6.3,6.3,1.3}, AlongX);
    Part(Root, Block, Rubber, {-6,0,-9}, {6,5,14}, FRotator(-16,0,0));
    if (bPump)
    {
        Part(Root, Tube, Alloy, {23,0,-4}, {4,4,32}, AlongX);
        Part(Root, Tube, Orange, {30,0,0}, {6,6,11}, AlongX);
        Part(Root, Block, Rubber, {19,0,-3}, {15,8,8});
        for (int32 I = 0; I < 4; ++I)
        {
            Part(Root, Tube, Orange, {-9+I*4.0,-4.5,0}, {3,3,7});
            Part(Root, Tube, Alloy, {-9+I*4.0,-4.5,3}, {3.3,3.3,1.6});
        }
    }
    else
    {
        Part(Root, Block, Ivory, {22,0,0}, {19,7,7});
        Part(Root, Block, Orange, {30,0,0}, {3,7.5,7.5});
        for (int32 I = 0; I < 4; ++I)
        {
            Part(Root, Block, Navy, {15+I*3.5,0,1}, {2,7.3,3}, FRotator(20,0,0));
        }
    }
    UStaticMeshComponent* Mag = Part(Root, Block, Alloy, {6,0,-10}, {8,6,bPump ? 11. : 17.}, FRotator(9,0,0));
    Part(Root, Block, Cyan, {-4,-4.5,2}, {8,.5,1});
    if (!bFirstPerson) return;

    Magazine[Slot] = Mag;
    // Open sight with no glass or post over the HUD's point of aim.
    for (const float Side : {-1.f, 1.f})
    {
        Part(Root, Block, Navy, {1,Side*4,9}, {4,1,8});
        Part(Root, Block, Cyan, {-1.1,Side*4,9}, {.5,1,1});
    }
    Part(Root, Block, Alloy, {1,0,13}, {4,9,1});
    Part(Root, Block, Visor, {-12,0,3}, {6,7,3});
    Part(Root, Block, Cyan, {-15.2,0,3}, {.5,4,.7});
    Part(Root, Block, Orange, {-10,0,1}, {2,9,6});
    Part(Root, Round, Rubber, {-6,1,-10}, {12,11,15});
    Part(Root, Round, Navy, {-14,7,-17}, {30,13,14}, FRotator(31,-25,0));
    Part(Root, Round, Rubber, {19,-3,-6}, {14,13,12});
    Part(Root, Round, Navy, {-1,-13,-14}, {42,13,14}, FRotator(22,25,0));
    Part(Root, Tube, Ivory, {9,-8,-11}, {14,14,14}, FRotator(68,25,0));
    Part(Root, Tube, Orange, {14,-6,-9}, {14.5,14.5,3}, FRotator(68,25,0));
}

void ASkyCharacter::UpdateVisuals(float Dt)
{
    if (!Suit) return;
    const bool bLocal = LocalView();
    if (bLocal && !ViewRig)
    {
        ViewRig = Joint(Camera, FVector::ZeroVector);
        for (int32 I = 0; I < 2; ++I)
        {
            ViewGuns[I] = Joint(ViewRig, FVector::ZeroVector);
            BuildGun(ViewGuns[I], I, true);
            ViewGuns[I]->SetVisibility(I == WeaponIndex, true);
        }
    }
    if (VisibleSlot != WeaponIndex)
    {
        if (VisibleSlot != INDEX_NONE)
        {
            DrawTime = SkyArms::Draw;
            PredictedUntil = -1.f;
            if (bLocal) Sound(SkyArms::Latch);
        }
        VisibleSlot = WeaponIndex;
        for (int32 I = 0; I < 2; ++I)
        {
            WorldGuns[I]->SetVisibility(I == VisibleSlot, true);
            if (ViewRig) ViewGuns[I]->SetVisibility(I == VisibleSlot, true);
        }
    }

    const float Speed = FMath::Clamp(float(GetVelocity().Size2D()) / 780.f, 0.f, 1.f);
    const bool bAir = GetCharacterMovement()->IsFalling();
    Phase = FMath::Fmod(Phase + Speed * Dt * 17.f, 2.f * PI);
    const float Step = FMath::Sin(Phase) * Speed;
    Flinch = FMath::Max(0.f, Flinch - Dt * 5.f);
    Recoil = FMath::FInterpTo(Recoil, 0.f, Dt, WeaponIndex ? 9.f : 16.f);
    DrawTime = FMath::Max(0.f, DrawTime - Dt);
    if (bShowingReload != bReloading)
    {
        bShowingReload = bReloading;
        ReloadTime = 0.f;
        if (bLocal) Sound(SkyArms::Latch);
    }
    if (bReloading) ReloadTime += Dt;
    const float ReloadAlpha = FMath::Min(1.f, ReloadTime / SkyArms::Guns[WeaponIndex].Reload);
    const float Tilt = bReloading ? FMath::Sin(ReloadAlpha * PI) : 0.f;

    // Crouching raises the default mesh relative to the capsule. Compress around the feet.
    const float Height = GetCapsuleComponent()->GetUnscaledCapsuleHalfHeight();
    const float Ratio = Height / 92.f;
    Suit->SetRelativeScale3D(FVector(1,1,Ratio));
    Suit->SetRelativeLocation(FVector(0,0,Height - 92.f));
    const float Swing = bAir ? 19.f : Step * 29.f;
    Legs[0]->SetRelativeRotation(FRotator(Swing,0,0));
    Legs[1]->SetRelativeRotation(FRotator(-Swing,0,0));
    const float Pitch = FMath::Clamp(float(FRotator::NormalizeAxis(GetBaseAimRotation().Pitch)), -65.f, 65.f);
    Shoulder->SetRelativeRotation(FRotator(Pitch - Tilt * 38.f + Recoil * 6.f, 0, -Tilt * 23.f));
    if (!bLocal) return;

    const bool bSighted = bLocalAim && !bReloading && DrawTime <= 0.f && InRound();
    AimBlend = FMath::FInterpTo(AimBlend, bSighted ? 1.f : 0.f, Dt, 16.f);
    const float Hip = 1.f - AimBlend;
    const float Run = bSprint && !bIsCrouched ? Hip * Speed : 0.f;
    const float Bob = bAir ? 0.f : Speed * FMath::Cos(2.f * Phase);
    const float StrafeSpeed = float(FVector::DotProduct(GetVelocity(), GetActorRightVector())) / 780.f;
    Lean = FMath::FInterpTo(Lean, StrafeSpeed, Dt, 9.f);
    Camera->SetRelativeLocation(FVector(0,0,BaseEyeHeight));
    Camera->SetFieldOfView(FMath::Lerp(96.f, WeaponIndex ? 78.f : 66.f, AimBlend)
                           + Run * 3.f + Flinch * 2.f + Recoil);
    Camera->FirstPersonFieldOfView = FMath::Lerp(79.f, 71.f, AimBlend);
    const float Lower = DrawTime / SkyArms::Draw;
    ViewRig->SetRelativeLocationAndRotation(
        FVector(49.f - Recoil * 4.f - Tilt * 3.f, Hip * (15.f + Step - Lean * 1.5f) + Tilt * 4.f,
                -9.f - Hip * (5.f + Bob * .75f + Run * 1.8f) - Lower * 16.f - Tilt * 5.f - Flinch),
        FRotator(Recoil * 4.f - Lower * 25.f + Tilt * 14.f, Hip * -5.f - Tilt * 9.f,
                 Hip * (Lean * 6.f + Step) - Tilt * 43.f + Flinch * 4.f));
    Magazine[WeaponIndex]->SetRelativeLocation(FVector(6,0,-10 - Tilt * Tilt * 22));
}

void ASkyCharacter::Kick(int32 Slot)
{
    Recoil = Slot ? 1.75f : 1.f;
    if (LocalView())
    {
        LocalNextShot = GetWorld()->GetTimeSeconds() + SkyArms::Guns[Slot].Interval;
        const float KickScale = FMath::Lerp(1.f, .64f, AimBlend);
        AddControllerPitchInput((Slot ? 1.85f : .37f) * KickScale);
        AddControllerYawInput(FMath::FRandRange(-.18f, .18f) * KickScale);
    }
    Sound(Slot);
}

void ASkyCharacter::MulticastShot_Implementation(int32 Slot, const TArray<FVector_NetQuantize>& Ends,
                                                 uint16 ImpactMask)
{
    if (!Suit || Health <= 0 || Ends.IsEmpty()) return;
    const bool bLocal = LocalView();
    if (!bLocal || GetWorld()->GetTimeSeconds() > PredictedUntil) Kick(Slot);
    PredictedUntil = -1.f;

    const USceneComponent* Gun = bLocal && ViewRig ? ViewGuns[Slot] : WorldGuns[Slot];
    const FVector Tip = Gun->GetComponentLocation() + Gun->GetForwardVector() * 46;
    const FVector ForwardDir = Gun->GetForwardVector();
    Pulse(Tip, Tip + ForwardDir * (Slot ? 30 : 18), Slot ? 8.f : 5.f, SkyArms::Hot, .042f);
    for (int32 I = 0; I < Ends.Num(); ++I)
    {
        const FVector End = Ends[I];
        if (FVector::DotProduct(End - Tip, ForwardDir) > 0)
        {
            Pulse(Tip + ForwardDir * 12, End, Slot ? .52f : .84f, Slot ? SkyArms::Hot : SkyArms::Cyan, .055f);
        }
        if (ImpactMask & (1u << I))
        {
            const FVector Point = End + (GetPawnViewLocation() - End).GetSafeNormal() * 3;
            for (int32 J = 0; J < (Slot ? 2 : 5); ++J)
            {
                Pulse(Point, Point + FMath::VRand() * FMath::FRandRange(6.f, 24.f),
                      1.6f, J % 2 ? SkyArms::Ivory : SkyArms::Hot, .10f);
            }
        }
    }
}

// Short-lived, world-space geometry also works in Shipping builds. Reuse instead of spawning actors.
void ASkyCharacter::Pulse(FVector From, FVector To, float Width, int32 Tint, float Duration)
{
    FPulse* Item = Pulses.FindByPredicate([](const FPulse& P) { return P.Left <= 0.f; });
    if (!Item)
    {
        if (Pulses.Num() >= 48) return;
        Item = &Pulses.AddDefaulted_GetRef();
        Item->Mesh = Part(GetRootComponent(), Block, Tint, FVector::ZeroVector, FVector::OneVector);
        Item->Mesh->SetAbsolute(true, true, true);
        Item->Mesh->SetCastShadow(false);
    }
    Item->Left = Duration;
    const FVector Length = To - From;
    Item->Mesh->SetWorldTransform(FTransform(Length.Rotation(), (From + To) * .5,
                                             FVector(Length.Size(), Width, Width) * .01));
    Item->Mesh->SetMaterial(0, Palette[Tint]);
    Item->Mesh->SetVisibility(true);
}

void ASkyCharacter::UpdatePulses(float Dt)
{
    for (FPulse& P : Pulses)
    {
        if (P.Left > 0.f)
        {
            P.Left -= Dt;
            if (P.Left <= 0.f) P.Mesh->SetVisibility(false);
        }
    }
}

// Generate a short mono PCM transient for each voice. The procedural FIFO belongs to one
// playback only, so simultaneous shots never compete for samples.
void ASkyCharacter::Sound(int32 Cue)
{
    using namespace SkyArms;
    if (IsNetMode(NM_DedicatedServer)) return;
    constexpr int32 Rate = 24000;
    const bool bShot = Cue == Rifle || Cue == Shotgun;
    const bool bSpatial = bShot && !LocalView();
    const float Duration = Cue == Shotgun ? .40f : bShot ? .245f : .155f;
    TArray<int16> PCM;
    PCM.SetNumUninitialized(FMath::RoundToInt(Duration * Rate));
    FRandomStream Noise(1297 + Cue);
    float Low = 0.f;
    float PhaseRad = 0.f;
    for (int32 I = 0; I < PCM.Num(); ++I)
    {
        const float T = float(I) / Rate;
        const float White = Noise.FRandRange(-1.f, 1.f);
        Low += .28f * (White - Low);
        float Sample;
        if (bShot || Cue == Hurt)
        {
            const float Base = Cue == Rifle ? 110.f : 66.f;
            PhaseRad += 2.f * PI * (Base + 235.f * FMath::Exp(-T * 75.f)) / Rate;
            Sample = (.49f * FMath::Sin(PhaseRad) + Low * .68f) * FMath::Exp(-T * 6.f / Duration);
            Sample += White * FMath::Exp(-T * 91.f) * (bShot ? .75f : .12f);
        }
        else if (Cue == Latch)
        {
            const float Time = T < .08f ? T : T - .08f;
            Sample = (White - Low) * FMath::Exp(-Time * 89.f) * .52f;
        }
        else
        {
            const float Hz = Cue == Kill ? (T < .055f ? 950.f : 1425.f) : 1780.f;
            PhaseRad += 2.f * PI * Hz / Rate;
            Sample = .37f * FMath::Sin(PhaseRad) * FMath::Exp(-T * (Cue == Kill ? 15.f : 42.f));
        }
        PCM[I] = int16(FMath::Clamp(Sample, -1.f, 1.f) * 29600.f);
    }
    USoundWaveProcedural* Wave = NewObject<USoundWaveProcedural>(this);
    Wave->SetSampleRate(Rate);
    Wave->NumChannels = 1;
    Wave->Duration = Duration;
    Wave->bLooping = false;
    Wave->QueueAudio(reinterpret_cast<const uint8*>(PCM.GetData()), PCM.Num() * sizeof(int16));

    UAudioComponent* Voice = NewObject<UAudioComponent>(this);
    Voice->SetAutoActivate(false);
    Voice->bAutoDestroy = true;
    Voice->bOverrideAttenuation = bSpatial;
    if (bSpatial)
    {
        Voice->AttenuationOverrides.AttenuationShapeExtents = FVector(200,0,0);
        Voice->AttenuationOverrides.FalloffDistance = 4300.f;
    }
    Voice->SetWorldLocation(GetActorLocation());
    Voice->SetSound(Wave);
    Voice->SetVolumeMultiplier(bSpatial ? .55f : .80f);
    Voice->RegisterComponent();
    Voice->Play();
    Voice->StopDelayed(Duration + .04f);
}
