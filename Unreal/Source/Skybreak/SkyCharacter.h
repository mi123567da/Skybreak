#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Character.h"
#include "Engine/NetSerialization.h"
#include "SkyCharacter.generated.h"

class UCameraComponent;
class UMaterialInterface;
class USceneComponent;
class UStaticMesh;
class UStaticMeshComponent;

UCLASS()
class SKYBREAK_API ASkyCharacter : public ACharacter
{
    GENERATED_BODY()

public:
    ASkyCharacter();
    virtual void Tick(float DeltaSeconds) override;
    virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;
    virtual float TakeDamage(float DamageAmount, const FDamageEvent& DamageEvent,
                             AController* EventInstigator, AActor* DamageCauser) override;

    UPROPERTY(ReplicatedUsing=OnRep_Health)
    int32 Health = 100;

    UPROPERTY(Replicated)
    int32 Ammo = 30;

    UPROPERTY(Replicated)
    int32 Reserve = 90;

    UPROPERTY(Replicated)
    int32 WeaponIndex = 0;

    UPROPERTY(Replicated)
    bool bReloading = false;

    UPROPERTY(Replicated)
    bool bAiming = false;

    float LastHitTime = -100.f;

    void BotFireAt(const FVector& Target);
    void BotReload();

protected:
    virtual void BeginPlay() override;
    virtual void SetupPlayerInputComponent(UInputComponent* PlayerInputComponent) override;
    virtual void UnPossessed() override;

private:
    void Forward(float Value);
    void Strafe(float Value);
    void Turn(float Value);
    void Look(float Value);
    void PressJump();
    void ReleaseJump();
    void PressCrouch();
    void ReleaseCrouch();
    void PressSprint();
    void ReleaseSprint();
    void PressFire();
    void ReleaseFire();
    void PressAim();
    void ReleaseAim();
    void SelectRifle();
    void SelectShotgun();
    void CycleWeapon();
    float MoveScale() const;

    UFUNCTION(Server, Reliable)
    void ServerTrigger(bool bDown);

    UFUNCTION(Server, Reliable)
    void ServerAim(bool bDown);

    UFUNCTION(Server, Reliable)
    void ServerEquip(int32 Slot);

    UFUNCTION(Server, Reliable)
    void ServerReload();

    UFUNCTION(Client, Unreliable)
    void ClientHit(bool bLethal);

    UFUNCTION(NetMulticast, Unreliable)
    void MulticastShot(int32 Slot, const TArray<FVector_NetQuantize>& Ends, uint16 ImpactMask);

    UFUNCTION()
    void OnRep_Health();

    bool InRound() const;
    bool LocalView() const;
    void UpdateCombat(float Now);
    void Equip(int32 Slot);
    void TryFire(const FVector& Direction);
    void StartReload();
    void ApplyDeath();

    // Only the equipped pair is exposed to the owning HUD. Swapping exchanges pairs.
    int32 OtherAmmo = 6;
    int32 OtherReserve = 24;
    bool bTriggerHeld = false;
    bool bWantAim = false;
    bool bSprint = false;
    bool bLocalAim = false;
    bool bLocalFire = false;
    bool bDead = false;
    float NextShot = 0.f;
    float EquipReady = 0.f;
    float ReloadEnd = 0.f;
    float NextSupply = 0.f;
    float BotCloseUntil = 0.f;
    float Bloom = 0.f;

    UPROPERTY()
    TObjectPtr<UCameraComponent> Camera;

    UPROPERTY()
    TObjectPtr<UStaticMesh> Block;

    UPROPERTY()
    TObjectPtr<UStaticMesh> Round;

    UPROPERTY()
    TObjectPtr<UStaticMesh> Tube;

    UPROPERTY()
    TObjectPtr<UMaterialInterface> Paint;

    UPROPERTY(Transient)
    TArray<TObjectPtr<UMaterialInterface>> Palette;

    // Registered components are owned by this pawn and last for its entire lifetime.
    USceneComponent* Suit = nullptr;
    USceneComponent* Shoulder = nullptr;
    USceneComponent* Legs[2] = {};
    USceneComponent* WorldGuns[2] = {};
    USceneComponent* ViewGuns[2] = {};
    USceneComponent* ViewRig = nullptr;
    UStaticMeshComponent* Magazine[2] = {};

    USceneComponent* Joint(USceneComponent* Parent, FVector Offset);
    UStaticMeshComponent* Part(USceneComponent* Parent, UStaticMesh* Shape, int32 Tint,
                               FVector Center, FVector Size, FRotator Rotation = FRotator::ZeroRotator);
    void BuildSuit();
    void BuildGun(USceneComponent* Root, int32 Slot, bool bFirstPerson);
    void UpdateVisuals(float Dt);
    void Kick(int32 Slot);
    void Pulse(FVector From, FVector To, float Width, int32 Tint, float Duration);
    void UpdatePulses(float Dt);
    void Sound(int32 Cue);

    struct FPulse
    {
        UStaticMeshComponent* Mesh = nullptr;
        float Left = 0.f;
    };
    TArray<FPulse> Pulses;
    float Phase = 0.f;
    float AimBlend = 0.f;
    float Recoil = 0.f;
    float Lean = 0.f;
    float ReloadTime = 0.f;
    float DrawTime = 0.f;
    float Flinch = 0.f;
    float PredictedUntil = -1.f;
    float LocalNextShot = 0.f;
    int32 VisibleSlot = INDEX_NONE;
    bool bShowingReload = false;
};
