#include "SkyBot.h"

#include "SkyArena.h"
#include "SkyCharacter.h"
#include "SkyMatch.h"
#include "CollisionQueryParams.h"
#include "CollisionShape.h"
#include "Components/CapsuleComponent.h"
#include "Engine/HitResult.h"
#include "Engine/World.h"
#include "EngineUtils.h"

namespace SkyBotAI
{
    constexpr double Arrival = 85.0;

    bool ClearShot(const ASkyCharacter& Body, const ASkyCharacter& Other, const FVector& Point)
    {
        FHitResult Hit;
        const FCollisionQueryParams Query(SCENE_QUERY_STAT(SkyBotSight), false, &Body);
        return !Body.GetWorld()->LineTraceSingleByChannel(Hit, Body.GetPawnViewLocation(),
            Point, ECC_Visibility, Query) || Hit.GetActor() == &Other;
    }

    // The arena deck is at Z=0. Keep the sweep just above it, independent
    // of the nominal waypoint height and the pawn's current jump/fall.
    struct FDeckProbe
    {
        explicit FDeckProbe(const ASkyCharacter& Body)
            : World(Body.GetWorld()), Query(SCENE_QUERY_STAT(SkyBotWalk), false, &Body),
              Geometry(ECR_Block)
        {
            float Radius, HalfHeight;
            Body.GetCapsuleComponent()->GetScaledCapsuleSize(Radius, HalfHeight);
            Shape = FCollisionShape::MakeCapsule(Radius, HalfHeight);
            Height = HalfHeight + 3.f;
            Margin = Radius + 15.f;
            Geometry.CollisionResponse.SetResponse(ECC_Pawn, ECR_Ignore);
        }

        bool Clear(FVector From, FVector To, bool bAvoidPawns = false) const
        {
            if (FMath::Abs(To.X) > 2400.0 - Margin || FMath::Abs(To.Y) > 2000.0 - Margin)
            {
                return false;
            }
            From.Z = To.Z = Height;
            return !World->SweepTestByChannel(From, To, FQuat::Identity, ECC_Pawn, Shape, Query,
                bAvoidPawns ? FCollisionResponseParams::DefaultResponseParam : Geometry);
        }

        FVector Steer(const FVector& Origin, const FVector& Desired, float Side) const
        {
            // Include moving characters locally, without cutting permanent route links.
            for (const float Angle : {0.f, 40.f, -40.f, 80.f, -80.f, 125.f, -125.f, 180.f})
            {
                const FVector Dir = Desired.RotateAngleAxis(Angle * Side, FVector::UpVector);
                const FVector Ahead = Origin + Dir * 135.0;
                if (Clear(Origin, Ahead, true) && World->LineTraceTestByChannel(
                    FVector(Ahead.X, Ahead.Y, Height), FVector(Ahead.X, Ahead.Y, -15.0),
                    ECC_Pawn, Query, Geometry))
                {
                    return Dir;
                }
            }
            return FVector::ZeroVector;
        }

        UWorld* World;
        FCollisionQueryParams Query;
        FCollisionResponseParams Geometry;
        FCollisionShape Shape;
        float Height;
        float Margin;
    };

    // A* over visible waypoint pairs. Probe only links that can improve
    // a route, and terminate as soon as the best node can reach the goal.
    void FindRoute(const FDeckProbe& Probe, const FVector& Start, const FVector& Goal,
        TArray<FVector>& OutRoute)
    {
        OutRoute.Reset();
        TArray<FVector> Points = ASkyArena::GetWaypoints();
        const int32 Source = Points.Add(Start);
        struct FNode
        {
            double Cost = TNumericLimits<double>::Max();
            int32 Parent = INDEX_NONE;
            bool bClosed = false;
        };
        TArray<FNode> Nodes;
        Nodes.SetNum(Points.Num());
        Nodes[Source].Cost = 0.0;
        for (;;)
        {
            int32 Best = INDEX_NONE;
            double Score = TNumericLimits<double>::Max();
            for (int32 I = 0; I < Nodes.Num(); ++I)
            {
                if (!Nodes[I].bClosed && Nodes[I].Cost < Score)
                {
                    const double Estimate = Nodes[I].Cost + FVector::Dist2D(Points[I], Goal);
                    if (Estimate < Score)
                    {
                        Score = Estimate;
                        Best = I;
                    }
                }
            }
            if (Best == INDEX_NONE)
            {
                return;
            }
            if (Probe.Clear(Points[Best], Goal))
            {
                OutRoute.Add(Goal);
                for (int32 I = Best; I != Source; I = Nodes[I].Parent)
                {
                    OutRoute.Add(Points[I]);
                }
                return;
            }

            Nodes[Best].bClosed = true;
            for (int32 I = 0; I < Source; ++I)
            {
                if (Nodes[I].bClosed)
                {
                    continue;
                }
                const double Cost = Nodes[Best].Cost + FVector::Dist2D(Points[Best], Points[I]);
                if (Cost < Nodes[I].Cost && Probe.Clear(Points[Best], Points[I]))
                {
                    Nodes[I].Cost = Cost;
                    Nodes[I].Parent = Best;
                }
            }
        }
    }
}

ASkyBot::ASkyBot()
{
    bWantsPlayerState = true;
    bReplicates = false;
    bSetControlRotationFromPawnOrientation = false;
    PrimaryActorTick.bCanEverTick = true;
    PrimaryActorTick.bStartWithTickEnabled = true;
}

void ASkyBot::PawnPendingDestroy(APawn* InPawn)
{
    // GameMode reuses this controller and its score after the old body is destroyed.
    if (InPawn && InPawn == GetPawn())
    {
        UnPossess();
    }
}

void ASkyBot::OnPossess(APawn* InPawn)
{
    Super::OnPossess(InPawn);
    ResetDecisions();
    if (GetPawn())
    {
        SetControlRotation(GetPawn()->GetActorRotation());
    }
}

void ASkyBot::OnUnPossess()
{
    ResetDecisions();
    Super::OnUnPossess();
}

void ASkyBot::ResetDecisions()
{
    Enemy.Reset();
    Route.Reset();
    MoveDirection = FVector::ZeroVector;
    NextThink = NextShot = ReactAt = SearchUntil = 0.0;
    SwitchSideAt = CheckProgressAt = EscapeUntil = ReplanAt = 0.0;
    Side = FMath::RandBool() ? 1.f : -1.f;
    BurstLeft = 0;
    ActiveRound = INDEX_NONE;
}

void ASkyBot::Tick(float DeltaSeconds)
{
    // AAIController can level pitch when there is no focus actor. Preserve
    // our previous aim so a close target can be tracked over several frames.
    const FRotator PreviousAim = GetControlRotation();
    Super::Tick(DeltaSeconds);
    if (!HasAuthority() || GetNetMode() == NM_Client)
    {
        return;
    }
    ASkyCharacter* Body = Cast<ASkyCharacter>(GetPawn());
    const ASkyGameState* Match = GetWorld()->GetGameState<ASkyGameState>();
    if (!IsValid(Body) || Body->Health <= 0 || !Match || Match->bLobby || Match->bFinished)
    {
        if (ActiveRound != INDEX_NONE)
        {
            ResetDecisions();
        }
        return;
    }
    if (ActiveRound != Match->RoundNumber)
    {
        ResetDecisions();
        ActiveRound = Match->RoundNumber;
    }

    const double Now = GetWorld()->GetTimeSeconds();
    if (Now >= NextThink)
    {
        NextThink = Now + FMath::FRandRange(0.08f, 0.11f);
        Think(*Body, Now);
    }

    // CharacterMovement consumes pending input every frame.
    Body->AddMovementInput(MoveDirection);
    const FVector Look = Enemy.IsValid() ? AimPoint - Body->GetPawnViewLocation() : MoveDirection;
    if (!Look.IsNearlyZero())
    {
        const FRotator Facing = FMath::RInterpConstantTo(PreviousAim, Look.Rotation(),
            DeltaSeconds, 300.f);
        SetControlRotation(Facing);
        Body->FaceRotation(Facing, DeltaSeconds);
    }
    TryFire(*Body, Now);
}

void ASkyBot::Think(ASkyCharacter& Body, double Now)
{
    const FVector Here = Body.GetActorLocation();
    const FVector Forward = GetControlRotation().Vector().GetSafeNormal2D();
    ASkyCharacter* Best = nullptr;
    double BestScore = 5200.0;
    for (TActorIterator<ASkyCharacter> It(GetWorld()); It; ++It)
    {
        ASkyCharacter* Other = *It;
        if (!IsValid(Other) || Other == &Body || Other->Health <= 0 || !Other->GetController())
        {
            continue;
        }
        const FVector Offset = Other->GetActorLocation() - Here;
        const bool bTracking = Other == Enemy.Get();
        const double Distance = Offset.Size2D();
        const double Score = Distance * (bTracking ? 0.72 : 1.0);
        if (Score >= BestScore || (!bTracking && Distance > 800.0 &&
            FVector::DotProduct(Forward, Offset.GetSafeNormal2D()) < -0.15))
        {
            continue;
        }

        FVector Point = Other->GetActorLocation() + FVector(0, 0, 22);
        if (!SkyBotAI::ClearShot(Body, *Other, Point))
        {
            Point = Other->GetPawnViewLocation();
            if (!SkyBotAI::ClearShot(Body, *Other, Point))
            {
                continue;
            }
        }
        Best = Other;
        BestScore = Score;
        AimPoint = Point;
    }

    if (Best != Enemy.Get())
    {
        Route.Reset();
        ReplanAt = 0.0;
        ReactAt = Now + FMath::FRandRange(0.24f, 0.46f);
        BurstLeft = 0;
        Enemy = Best;
    }
    if (Best)
    {
        LastSeen = Best->GetActorLocation();
        SearchUntil = Now + 3.0;
    }
    else if (Now < SearchUntil && FVector::Dist2D(Here, LastSeen) < 120.0)
    {
        SearchUntil = 0.0;
        Route.Reset();
    }

    const bool bLowAmmo = Body.Ammo <= (Body.WeaponIndex == 1 ? 2 : 8);
    if (!Body.bReloading && Body.Reserve > 0 && (Body.Ammo <= 0 || (!Best && bLowAmmo)))
    {
        Body.BotReload();
    }

    if (Now >= SwitchSideAt)
    {
        Side = -Side;
        SwitchSideAt = Now + FMath::FRandRange(0.65f, 1.45f);
    }
    if (Now >= CheckProgressAt)
    {
        if (CheckProgressAt > 0.0 && FVector::Dist2D(Here, ProgressOrigin) < 60.0)
        {
            // Break oscillation against corners or another pawn before replanning.
            Side = -Side;
            EscapeDirection = (-Forward).RotateAngleAxis(Side * FMath::FRandRange(20.f, 75.f),
                FVector::UpVector);
            EscapeUntil = Now + FMath::FRandRange(0.32f, 0.55f);
            Route.Reset();
            ReplanAt = 0.0;
        }
        ProgressOrigin = Here;
        CheckProgressAt = Now + 0.72;
    }

    const SkyBotAI::FDeckProbe Probe(Body);
    FVector Desired;
    if (Now < EscapeUntil)
    {
        Desired = EscapeDirection;
    }
    else if (Best)
    {
        const FVector ToEnemy = (LastSeen - Here).GetSafeNormal2D();
        const FVector Lateral(-ToEnemy.Y * Side, ToEnemy.X * Side, 0);
        const double Range = Body.WeaponIndex == 1 ? 520.0 : 1250.0;
        const double Distance = FVector::Dist2D(Here, LastSeen);
        if (Body.bReloading || Body.Ammo <= 0 || Distance < Range * 0.52)
        {
            Desired = Lateral - ToEnemy * 0.8;
        }
        else if (Distance > Range)
        {
            // Seeing over a crate does not imply a walkable path to the enemy.
            Desired = Probe.Clear(Here, LastSeen) ? ToEnemy + Lateral * 0.22
                : Navigate(Body, Now, true);
        }
        else
        {
            Desired = Lateral;
        }
    }
    else
    {
        Desired = Navigate(Body, Now, Now < SearchUntil);
    }
    MoveDirection = Probe.Steer(Here, Desired.GetSafeNormal2D(), Side);
}

FVector ASkyBot::Navigate(ASkyCharacter& Body, double Now, bool bPursuing)
{
    const FVector Here = Body.GetActorLocation();
    const SkyBotAI::FDeckProbe Probe(Body);
    if (Now >= ReplanAt || (!Route.IsEmpty() && !Probe.Clear(Here, Route.Last())))
    {
        FVector Goal = LastSeen;
        if (!bPursuing)
        {
            TArray<FVector> Options = ASkyArena::GetWaypoints();
            Options.RemoveAll([&Here](const FVector& P) { return FVector::Dist2D(P, Here) < 700.0; });
            Goal = Options.IsEmpty() ? FVector(0, 0, 100) : Options[FMath::RandHelper(Options.Num())];
        }
        SkyBotAI::FindRoute(Probe, Here, Goal, Route);
        ReplanAt = Now + (Route.IsEmpty() ? 0.5 : (bPursuing ? 0.85 : 7.0));
    }

    // Avoid rounding a corner early when the next link still clips cover.
    while (!Route.IsEmpty() && FVector::Dist2D(Here, Route.Last()) < SkyBotAI::Arrival &&
        (Route.Num() == 1 || Probe.Clear(Here, Route[Route.Num() - 2])))
    {
        Route.Pop(EAllowShrinking::No);
        if (Route.IsEmpty())
        {
            ReplanAt = 0.0;
        }
    }
    return Route.IsEmpty() ? GetControlRotation().Vector() : Route.Last() - Here;
}

void ASkyBot::TryFire(ASkyCharacter& Body, double Now)
{
    ASkyCharacter* Other = Enemy.Get();
    if (!Other || Other->Health <= 0 || !Other->GetController() || Body.bReloading ||
        Body.Ammo <= 0 || Now < ReactAt || Now < NextShot)
    {
        return;
    }

    const bool bShotgun = Body.WeaponIndex == 1;
    const FVector Eye = Body.GetPawnViewLocation();
    const FVector Offset = AimPoint - Eye;
    const double Distance = Offset.Size();
    if (Distance > (bShotgun ? 1500.0 : 5200.0) ||
        FVector::DotProduct(GetControlRotation().Vector(), Offset.GetSafeNormal()) < 0.997)
    {
        return;
    }

    // Revalidate between perception updates. Never aim at a hidden pawn's new location.
    NextShot = Now + 0.08;
    const FVector CurrentPoint = Other->GetActorLocation() + (AimPoint - LastSeen);
    if (!SkyBotAI::ClearShot(Body, *Other, CurrentPoint))
    {
        return;
    }
    const FVector Shot = AimPoint + FMath::VRand() * (12.0 + Distance * 0.027);
    if (!SkyBotAI::ClearShot(Body, *Other, Shot))
    {
        return;
    }

    if (bShotgun)
    {
        NextShot = Now + 0.94;
    }
    else
    {
        if (BurstLeft <= 0)
        {
            BurstLeft = FMath::RandRange(3, 6);
        }
        --BurstLeft;
        NextShot = Now + (BurstLeft > 0 ? 0.145 : FMath::FRandRange(0.3f, 0.5f));
    }
    Body.BotFireAt(Shot);
}
