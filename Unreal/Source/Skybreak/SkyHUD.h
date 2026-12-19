#pragma once

#include "CoreMinimal.h"
#include "Engine/EngineBaseTypes.h"
#include "GameFramework/HUD.h"
#include "GameFramework/PlayerController.h"
#include "InputCoreTypes.h"
#include "Net/Core/Connection/NetEnums.h"
#include "SkyHUD.generated.h"

class ASkyCharacter;
class ASkyGameState;
class UNetDriver;
struct FInputKeyEventArgs;

UCLASS()
class SKYBREAK_API ASkyController : public APlayerController
{
    GENERATED_BODY()

public:
    virtual bool InputKey(const FInputKeyEventArgs& Params) override;

protected:
    virtual void BeginPlay() override;
    virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;

private:
    friend class ASkyHUD;

    void EditAddress(const FKey& Key);
    void ActivateOption(bool bInLobby);
    void SetMenuOpen(bool bOpen);
    void ReturnToLobby();
    void QueueRecovery(UWorld* FailedWorld);
    void NetworkFailed(UWorld* FailedWorld, UNetDriver* Driver, ENetworkFailure::Type Reason, const FString& Error);
    void TravelFailed(UWorld* FailedWorld, ETravelFailure::Type Reason, const FString& Error);

    FString Address;
    FString Notice;
    int32 Selection = 0;
    bool bEditingAddress = false;
    bool bMenuOpen = false;
    bool bPausedLocally = false;
    bool bConnecting = false;
    bool bLeaving = false;
    bool bRecovering = false;
};

UCLASS()
class SKYBREAK_API ASkyHUD : public AHUD
{
    GENERATED_BODY()

public:
    virtual void DrawHUD() override;

private:
    void Box(float X, float Y, float Width, float Height, FLinearColor Tint);
    void Stroke(float X, float Y, float EndX, float EndY, float Width, FLinearColor Tint);
    void Label(const FString& Value, float X, float Y, float Height, FLinearColor Tint,
               float Align = 0.f, float MaxWidth = 0.f);
    void DrawLobby(const ASkyController& PC);
    void DrawMenu(const ASkyController& PC, bool bInLobby);
    void DrawMatch(const ASkyController& PC, const ASkyGameState& State);
    void DrawBoard(const ASkyController& PC, const ASkyGameState& State);
    void DrawVitals(const ASkyCharacter& Soldier);

    float Unit = 1.f;
    float HalfWidth = 640.f;
    float HalfHeight = 360.f;
    TWeakObjectPtr<ASkyCharacter> TrackedPawn;
    int32 PreviousHealth = 0;
    double DamageTime = -1.0;
    FString Feed;
    double FeedTime = -10.0;
};
