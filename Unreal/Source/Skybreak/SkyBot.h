#pragma once

#include "CoreMinimal.h"
#include "AIController.h"
#include "SkyBot.generated.h"

class ASkyCharacter;

UCLASS()
class SKYBREAK_API ASkyBot : public AAIController
{
    GENERATED_BODY()

public:
    ASkyBot();

    virtual void Tick(float DeltaSeconds) override;
    virtual void PawnPendingDestroy(APawn* InPawn) override;

protected:
    virtual void OnPossess(APawn* InPawn) override;
    virtual void OnUnPossess() override;

private:
    void ResetDecisions();
    void Think(ASkyCharacter& Body, double Now);
    FVector Navigate(ASkyCharacter& Body, double Now, bool bPursuing);
    void TryFire(ASkyCharacter& Body, double Now);

    TWeakObjectPtr<ASkyCharacter> Enemy;
    FVector LastSeen = FVector::ZeroVector;
    FVector AimPoint = FVector::ZeroVector;
    FVector MoveDirection = FVector::ZeroVector;
    FVector ProgressOrigin = FVector::ZeroVector;
    FVector EscapeDirection = FVector::ZeroVector;

    // A reversed stack, with the immediate destination at the end.
    TArray<FVector> Route;
    double NextThink = 0.0;
    double NextShot = 0.0;
    double ReactAt = 0.0;
    double SearchUntil = 0.0;
    double SwitchSideAt = 0.0;
    double CheckProgressAt = 0.0;
    double EscapeUntil = 0.0;
    double ReplanAt = 0.0;
    float Side = 1.f;
    int32 BurstLeft = 0;
    int32 ActiveRound = INDEX_NONE;
};
