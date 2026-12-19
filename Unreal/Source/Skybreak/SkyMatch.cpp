#include "SkyMatch.h"

#include "SkyArena.h"
#include "SkyBot.h"
#include "SkyCharacter.h"
#include "SkyHUD.h"
#include "Engine/World.h"
#include "GameFramework/Controller.h"
#include "GameFramework/GameSession.h"
#include "GameFramework/PlayerController.h"
#include "Kismet/GameplayStatics.h"
#include "Net/UnrealNetwork.h"

namespace SkyRules
{
    constexpr int32 RoundSeconds = 300;
    constexpr int32 KillLimit = 12;
    constexpr double RespawnDelay = 2.5;
    constexpr double Intermission = 8.0;
    constexpr double FeedDuration = 4.0;
}

void ASkyPlayerState::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
    Super::GetLifetimeReplicatedProps(OutLifetimeProps);
    DOREPLIFETIME(ASkyPlayerState, Kills);
    DOREPLIFETIME(ASkyPlayerState, Deaths);
}

void ASkyGameState::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
    Super::GetLifetimeReplicatedProps(OutLifetimeProps);
    DOREPLIFETIME(ASkyGameState, bLobby);
    DOREPLIFETIME(ASkyGameState, RoundNumber);
    DOREPLIFETIME(ASkyGameState, SecondsLeft);
    DOREPLIFETIME(ASkyGameState, bFinished);
    DOREPLIFETIME(ASkyGameState, Winner);
    DOREPLIFETIME(ASkyGameState, LastElimination);
}

ASkyGameMode::ASkyGameMode()
{
    GameStateClass = ASkyGameState::StaticClass();
    PlayerStateClass = ASkyPlayerState::StaticClass();
    PlayerControllerClass = ASkyController::StaticClass();
    HUDClass = ASkyHUD::StaticClass();
    DefaultPawnClass = ASkyCharacter::StaticClass();
    SpectatorClass = nullptr;
    PrimaryActorTick.bCanEverTick = true;
    PrimaryActorTick.bStartWithTickEnabled = false;
}

void ASkyGameMode::InitGame(const FString& MapName, const FString& Options, FString& ErrorMessage)
{
    Super::InitGame(MapName, Options, ErrorMessage);
    if (!ErrorMessage.IsEmpty()) return;

    // GameSession reads Game.ini and URL overrides before this point.
    if (GameSession)
    {
        GameSession->MaxPlayers = Capacity;
        GameSession->MaxSpectators = 0;
    }
    bPlay = UGameplayStatics::ParseOption(Options, TEXT("play")) == TEXT("1");
    RequestedBots = bPlay ? FMath::Clamp(UGameplayStatics::GetIntOption(Options, TEXT("bots"), 3),
        0, Capacity - 1) : 0;

    // GameMode exists only on authority. The replicated actor builds the station on each peer.
    Arena = GetWorld()->SpawnActor<ASkyArena>(FVector::ZeroVector, FRotator::ZeroRotator);
    Starts = ASkyArena::GetStarts();
    if (!Arena.IsValid() || Starts.Num() < Capacity)
    {
        ErrorMessage = TEXT("Skybreak requires a station and eight spawn transforms.");
        bPlay = false;
    }
}

AActor* ASkyGameMode::ChoosePlayerStart_Implementation(AController* /*Player*/)
{
    // InitNewPlayer needs a non-null login anchor even in the pawn-free Entry lobby.
    // The real spawn uses an arena transform in RestartPlayer, never this origin.
    return Arena.Get();
}

APlayerController* ASkyGameMode::Login(UPlayer* NewPlayer, ENetRole InRemoteRole, const FString& Portal,
    const FString& Options, const FUniqueNetIdRepl& UniqueId, FString& ErrorMessage)
{
    FSeat* Available = nullptr;
    for (FSeat& Seat : Seats)
    {
        if (!Seat.Controller.IsValid())
        {
            Available = &Seat;
            break;
        }
        if (Cast<ASkyBot>(Seat.Controller.Get())) Available = &Seat;
    }
    if (!Available || UGameplayStatics::GetIntOption(Options, TEXT("SpectatorOnly"), 0) != 0)
    {
        ErrorMessage = Available ? TEXT("No spectator slots.") : TEXT("Server full.");
        return nullptr;
    }

    // Keep the bot and its score if the engine rejects this connection.
    APlayerController* Joining = Super::Login(NewPlayer, InRemoteRole, Portal, Options, UniqueId, ErrorMessage);
    if (!IsValid(Joining)) return nullptr;

    ASkyBot* LeavingBot = Cast<ASkyBot>(Available->Controller.Get());
    RetireBody(*Available);
    Available->Controller = Joining;
    if (LeavingBot) LeavingBot->Destroy();
    return Joining;
}

ASkyGameMode::FSeat* ASkyGameMode::FindSeat(AController* Controller)
{
    if (!Controller) return nullptr;
    for (FSeat& Seat : Seats)
    {
        if (Seat.Controller.Get() == Controller) return &Seat;
    }
    return nullptr;
}

void ASkyGameMode::RetireBody(FSeat& Seat)
{
    ASkyCharacter* Body = Seat.Body.Get();
    Seat.Body.Reset();
    Seat.RespawnAt = 0.0;
    if (!Body) return;

    // Unpossess first so destroying the pawn cannot dispose of its AI controller.
    if (AController* OwnerController = Body->GetController())
    {
        OwnerController->UnPossess();
    }
    Body->Destroy();
}

void ASkyGameMode::Logout(AController* Exiting)
{
    if (FSeat* Seat = FindSeat(Exiting))
    {
        RetireBody(*Seat);
        Seat->Controller.Reset();
        CheckBotsAt = 0.0;
    }
    Super::Logout(Exiting);
}

void ASkyGameMode::FillBots()
{
    // Reconcile outside Logout: during travel or teardown no new actors should be spawned.
    CheckBotsAt = GetWorld()->GetTimeSeconds() + 1.0;
    int32 Missing = RequestedBots;
    for (FSeat& Seat : Seats)
    {
        if (!Seat.Controller.IsValid()) RetireBody(Seat);
        else if (Cast<ASkyBot>(Seat.Controller.Get())) --Missing;
    }

    for (int32 Index = Capacity - 1; Index >= 0 && Missing > 0; --Index)
    {
        FSeat& Seat = Seats[Index];
        if (Seat.Controller.IsValid()) continue;

        ASkyBot* Bot = GetWorld()->SpawnActor<ASkyBot>();
        // ASkyBot sets bWantsPlayerState, so the engine creates and registers its PS.
        ASkyPlayerState* Stats = Bot ? Bot->GetPlayerState<ASkyPlayerState>() : nullptr;
        if (!Stats)
        {
            if (Bot) Bot->Destroy();
            UE_LOG(LogTemp, Error, TEXT("Skybreak could not create a bot with ASkyPlayerState."));
            break;
        }

        const int32 Number = Capacity - Index;
        Stats->SetIsABot(true);
        Stats->SetPlayerId(1000000 + Number);
        Stats->SetPlayerName(FString::Printf(TEXT("RELAY-%02d"), Number));
        Stats->ForceNetUpdate();
        Seat.Controller = Bot;
        --Missing;
    }
}

FTransform ASkyGameMode::SelectSpawn() const
{
    // Randomize equivalent starts, then maximize distance to the nearest living player.
    const int32 First = FMath::RandHelper(Starts.Num());
    int32 Best = First;
    double BestClearance = -1.0;
    for (int32 Offset = 0; Offset < Starts.Num(); ++Offset)
    {
        const int32 Index = (First + Offset) % Starts.Num();
        const FVector Point = Starts[Index].GetLocation();
        double Clearance = TNumericLimits<double>::Max();
        for (const FSeat& Seat : Seats)
        {
            const ASkyCharacter* Other = Seat.Body.Get();
            if (Other && Other->Health > 0)
            {
                Clearance = FMath::Min(Clearance, FVector::DistSquared2D(Point, Other->GetActorLocation()));
            }
        }
        if (Clearance > BestClearance)
        {
            Best = Index;
            BestClearance = Clearance;
        }
    }
    return Starts[Best];
}

void ASkyGameMode::RestartPlayer(AController* NewPlayer)
{
    const ASkyGameState* State = GetGameState<ASkyGameState>();
    FSeat* Seat = FindSeat(NewPlayer);
    if (!Seat || !State || State->bLobby || State->bFinished || Starts.IsEmpty() ||
        Seat->RespawnAt > 0.0 || Seat->Body.IsValid() || NewPlayer->GetPawn()) return;

    // Engine path spawns DefaultPawnClass, possesses it and applies the start rotation for PC and AI.
    RestartPlayerAtTransform(NewPlayer, SelectSpawn());
    Seat->Body = Cast<ASkyCharacter>(NewPlayer->GetPawn());
    if (!Seat->Body.IsValid()) Seat->RespawnAt = GetWorld()->GetTimeSeconds() + 0.5;
}

void ASkyGameMode::StartPlay()
{
    Super::StartPlay();
    // Arena.BeginPlay has installed the collision geometry before any character is placed.
    ASkyGameState* State = GetGameState<ASkyGameState>();
    if (!bPlay || !State || !State->bLobby) return;
    StartRound(*State);
    SetActorTickEnabled(true);
}

void ASkyGameMode::StartRound(ASkyGameState& State)
{
    // Clear every old pawn before selecting any new start. Keep controllers and connections.
    for (FSeat& Seat : Seats) RetireBody(Seat);
    FillBots();

    State.bLobby = false;
    State.bFinished = false;
    ++State.RoundNumber;
    State.SecondsLeft = SkyRules::RoundSeconds;
    State.Winner.Reset();
    State.LastElimination.Reset();
    PhaseEndsAt = GetWorld()->GetTimeSeconds() + SkyRules::RoundSeconds;

    for (FSeat& Seat : Seats)
    {
        AController* Participant = Seat.Controller.Get();
        if (!Participant) continue;
        if (ASkyPlayerState* Stats = Participant->GetPlayerState<ASkyPlayerState>())
        {
            Stats->Kills = Stats->Deaths = 0;
            Stats->SetScore(0.f);
            Stats->ForceNetUpdate();
        }
        RestartPlayer(Participant);
    }
    State.ForceNetUpdate();
}

void ASkyGameMode::Eliminated(ASkyCharacter* Victim, AController* Killer)
{
    ASkyGameState* State = GetGameState<ASkyGameState>();
    if (!HasAuthority() || !State || State->bLobby || State->bFinished ||
        !IsValid(Victim) || Victim->Health > 0) return;

    AController* Lost = Victim->GetController();
    FSeat* Seat = FindSeat(Lost);
    if (!Seat || Seat->Body.Get() != Victim || Seat->RespawnAt > 0.0) return;

    const double Now = GetWorld()->GetTimeSeconds();
    if (Now >= PhaseEndsAt)
    {
        FinishRound(*State);
        return;
    }
    Seat->RespawnAt = Now + SkyRules::RespawnDelay;

    ASkyPlayerState* Dead = Lost->GetPlayerState<ASkyPlayerState>();
    if (!Dead) return;
    ++Dead->Deaths;
    Dead->ForceNetUpdate();

    ASkyPlayerState* Scorer = Killer != Lost && FindSeat(Killer)
        ? Killer->GetPlayerState<ASkyPlayerState>() : nullptr;
    if (Scorer)
    {
        ++Scorer->Kills;
        Scorer->SetScore(static_cast<float>(Scorer->Kills));
        Scorer->ForceNetUpdate();
        State->LastElimination = FString::Printf(TEXT("%s  >  %s  [%d]"),
            *Scorer->GetPlayerName().Left(22), *Dead->GetPlayerName().Left(22), Scorer->Kills);
    }
    else
    {
        State->LastElimination = FString::Printf(TEXT("%s  /  DOWN  [%d]"),
            *Dead->GetPlayerName().Left(22), Dead->Deaths);
    }
    ClearFeedAt = Now + SkyRules::FeedDuration;
    State->ForceNetUpdate();
    if (Scorer && Scorer->Kills >= SkyRules::KillLimit) FinishRound(*State);
}

void ASkyGameMode::FinishRound(ASkyGameState& State)
{
    const ASkyPlayerState* Leader = nullptr;
    bool bTied = false;
    for (const FSeat& Seat : Seats)
    {
        const AController* Participant = Seat.Controller.Get();
        if (!Participant) continue;
        const ASkyPlayerState* Stats = Participant->GetPlayerState<ASkyPlayerState>();
        if (!Stats) continue;
        if (!Leader || Stats->Kills > Leader->Kills ||
            (Stats->Kills == Leader->Kills && Stats->Deaths < Leader->Deaths))
        {
            Leader = Stats;
            bTied = false;
        }
        else if (Stats->Kills == Leader->Kills && Stats->Deaths == Leader->Deaths)
        {
            bTied = true;
        }
    }

    State.bFinished = true;
    State.SecondsLeft = 0;
    State.Winner = Leader && !bTied && Leader->Kills > 0 ? Leader->GetPlayerName() : FString(TEXT("DRAW"));
    PhaseEndsAt = GetWorld()->GetTimeSeconds() + SkyRules::Intermission;
    State.ForceNetUpdate();
}

void ASkyGameMode::Tick(float DeltaSeconds)
{
    Super::Tick(DeltaSeconds);
    ASkyGameState* State = GetGameState<ASkyGameState>();
    if (!State || State->bLobby) return;

    // Absolute game-time deadlines survive hitches and respect standalone pause.
    const double Now = GetWorld()->GetTimeSeconds();
    if (Now >= PhaseEndsAt)
    {
        if (State->bFinished) StartRound(*State);
        else FinishRound(*State);
        return;
    }

    if (!State->LastElimination.IsEmpty() && Now >= ClearFeedAt)
    {
        State->LastElimination.Reset();
        State->ForceNetUpdate();
    }
    if (!State->bFinished)
    {
        const int32 Seconds = static_cast<int32>(FMath::CeilToInt(PhaseEndsAt - Now));
        if (Seconds != State->SecondsLeft)
        {
            State->SecondsLeft = Seconds;
            State->ForceNetUpdate();
        }
        if (Now >= CheckBotsAt) FillBots();
    }

    // Finish retiring eliminated bodies during the results screen, but defer all new spawns.
    for (FSeat& Seat : Seats)
    {
        AController* Participant = Seat.Controller.Get();
        if (!Participant || Now < Seat.RespawnAt) continue;
        if (Seat.RespawnAt > 0.0) RetireBody(Seat);
        if (!State->bFinished && !Seat.Body.IsValid()) RestartPlayer(Participant);
    }
}
