#pragma once

#include "CoreMinimal.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/GameStateBase.h"
#include "GameFramework/PlayerState.h"
#include "SkyMatch.generated.h"

class ASkyArena;
class ASkyCharacter;

UCLASS()
class SKYBREAK_API ASkyPlayerState : public APlayerState
{
    GENERATED_BODY()

public:
    virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

    UPROPERTY(Replicated)
    int32 Kills = 0;

    UPROPERTY(Replicated)
    int32 Deaths = 0;
};

UCLASS()
class SKYBREAK_API ASkyGameState : public AGameStateBase
{
    GENERATED_BODY()

public:
    virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

    UPROPERTY(Replicated)
    bool bLobby = true;

    UPROPERTY(Replicated)
    int32 RoundNumber = 0;

    UPROPERTY(Replicated)
    int32 SecondsLeft = 0;

    UPROPERTY(Replicated)
    bool bFinished = false;

    UPROPERTY(Replicated)
    FString Winner;

    UPROPERTY(Replicated)
    FString LastElimination;
};

UCLASS()
class SKYBREAK_API ASkyGameMode : public AGameModeBase
{
    GENERATED_BODY()

public:
    ASkyGameMode();

    virtual void InitGame(const FString& MapName, const FString& Options, FString& ErrorMessage) override;
    virtual APlayerController* Login(UPlayer* NewPlayer, ENetRole InRemoteRole, const FString& Portal,
        const FString& Options, const FUniqueNetIdRepl& UniqueId, FString& ErrorMessage) override;
    virtual void Logout(AController* Exiting) override;
    virtual AActor* ChoosePlayerStart_Implementation(AController* Player) override;
    virtual void RestartPlayer(AController* NewPlayer) override;
    virtual void StartPlay() override;
    virtual void Tick(float DeltaSeconds) override;

    void Eliminated(ASkyCharacter* Victim, AController* Killer);

private:
    static constexpr int32 Capacity = 8;

    // The controller owns the score. A deadline belongs to just this body and seat.
    struct FSeat
    {
        TWeakObjectPtr<AController> Controller;
        TWeakObjectPtr<ASkyCharacter> Body;
        double RespawnAt = 0.0;
    };

    FSeat* FindSeat(AController* Controller);
    void RetireBody(FSeat& Seat);
    void FillBots();
    void StartRound(ASkyGameState& State);
    void FinishRound(ASkyGameState& State);
    FTransform SelectSpawn() const;

    FSeat Seats[Capacity];
    TWeakObjectPtr<ASkyArena> Arena;
    TArray<FTransform> Starts;
    int32 RequestedBots = 0;
    bool bPlay = false;
    double PhaseEndsAt = 0.0;
    double CheckBotsAt = 0.0;
    double ClearFeedAt = 0.0;
};
