#include "SkyArena.h"

#include "Components/BoxComponent.h"
#include "Components/DirectionalLightComponent.h"
#include "Components/ExponentialHeightFogComponent.h"
#include "Components/InstancedStaticMeshComponent.h"
#include "Components/SceneComponent.h"
#include "Components/SkyAtmosphereComponent.h"
#include "Components/SkyLightComponent.h"
#include "Engine/StaticMesh.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "Materials/MaterialInterface.h"
#include "Math/RandomStream.h"
#include "UObject/ConstructorHelpers.h"

namespace SkyRelay
{
    // Positive quadrant, reflected across both axes. Z is the bottom, sizes are
    // full extents in cm. This table drives both rendering and collision.
    enum class EPart { Deck, Rail, Fence, Pylon, Span, Freight, Screen, Case };

    struct FPart
    {
        EPart Kind;
        int32 X, Y, Z, Width, Depth, Height;
    };

    constexpr FPart Layout[] = {
        { EPart::Deck,       0,    0, -80, 4800, 4000,  80 },
        { EPart::Rail,    2380,    0,   0,   40, 4000, 108 },
        { EPart::Rail,       0, 1980,   0, 4720,   40, 108 },
        { EPart::Fence,   2380,    0, 108,   40, 4000, 1800 },
        { EPart::Fence,      0, 1980, 108, 4720,   40, 1800 },

        { EPart::Pylon,    480,    0,   0,  260,  540, 480 },
        { EPart::Span,       0,    0, 480, 1220,  540, 130 },
        { EPart::Case,    1020,    0,   0,  230,  360, 112 },
        { EPart::Case,       0,  780,   0,  320,  210, 112 },
        { EPart::Freight,  980,  760,   0,  360,  260, 250 },
        { EPart::Freight, 1550, 1200,   0,  540,  280, 280 },
        { EPart::Screen,  1550,    0,   0,  230,  580, 320 },
        { EPart::Screen,     0, 1250,   0,  600,  220, 320 },
        { EPart::Screen,   850, 1760,   0,  260,  400, 245 },
        { EPart::Screen,  2180,  700,   0,  360,  220, 245 }
    };

    constexpr int32 Signs[] = { -1, 1 };

    template<typename T>
    T* NewPart(ASkyArena& Owner, EComponentMobility::Type Mobility)
    {
        T* Part = NewObject<T>(&Owner);
        Part->SetMobility(Mobility);
        Part->SetupAttachment(Owner.GetRootComponent());
        Owner.AddInstanceComponent(Part);
        return Part;
    }

    // Only the ledge extensions are pawn-only, so a shot over a guardrail
    // can leave the station. Static bases never require relative movement.
    void AddCollision(ASkyArena& Owner, const FPart& Part)
    {
        UBoxComponent* Box = NewPart<UBoxComponent>(Owner, EComponentMobility::Static);
        Box->InitBoxExtent(FVector(Part.Width, Part.Depth, Part.Height) * 0.5);
        Box->SetRelativeLocation(FVector(Part.X, Part.Y, Part.Z + Part.Height * 0.5));
        Box->SetGenerateOverlapEvents(false);
        Box->SetCanEverAffectNavigation(false);
        Box->SetCollisionObjectType(ECC_WorldStatic);
        Box->SetCollisionEnabled(ECollisionEnabled::QueryAndPhysics);
        Box->SetCollisionResponseToAllChannels(ECR_Block);
        if (Part.Kind == EPart::Fence)
        {
            Box->SetCollisionResponseToAllChannels(ECR_Ignore);
            Box->SetCollisionResponseToChannel(ECC_Pawn, ECR_Block);
        }
        Box->RegisterComponent();
    }

    void AddDaylight(ASkyArena& Owner)
    {
        auto* Sun = NewPart<UDirectionalLightComponent>(Owner, EComponentMobility::Movable);
        Sun->SetRelativeRotation(FRotator(-49, -32, 0));
        Sun->SetAtmosphereSunLight(true);
        Sun->SetIntensity(12.f);
        Sun->SetLightColor(FLinearColor(1.f, 0.94f, 0.83f));
        Sun->SetDynamicShadowDistanceMovableLight(6400.f);
        Sun->RegisterComponent();

        auto* Sky = NewPart<USkyAtmosphereComponent>(Owner, EComponentMobility::Movable);
        Sky->RegisterComponent();

        auto* Mist = NewPart<UExponentialHeightFogComponent>(Owner, EComponentMobility::Movable);
        Mist->SetRelativeLocation(FVector(0, 0, -900));
        Mist->SetFogDensity(0.024f);
        Mist->SetFogHeightFalloff(0.34f);
        Mist->SetStartDistance(3900.f);
        Mist->SetFogInscatteringColor(FLinearColor(0.46f, 0.68f, 0.92f));
        Mist->RegisterComponent();

        // The sun never moves. A single scene capture is sufficient.
        auto* Fill = NewPart<USkyLightComponent>(Owner, EComponentMobility::Movable);
        Fill->SetRelativeLocation(FVector(0, 0, 1300));
        Fill->SetIntensity(1.35f);
        Fill->RegisterComponent();
    }

    enum EFinish { Ink, Steel, Deck, Shell, Orange, Cyan, White, Cloud, Count };
    const FLinearColor Colors[Count] = {
        {0.018f, 0.039f, 0.081f}, {0.082f, 0.154f, 0.233f},
        {0.255f, 0.340f, 0.401f}, {0.83f, 0.80f, 0.68f},
        {1.00f, 0.170f, 0.018f}, {0.014f, 0.700f, 0.91f},
        {0.92f, 0.96f, 1.00f}, {0.79f, 0.89f, 0.98f}
    };

    struct FBatch
    {
        UStaticMesh* Mesh = nullptr;
        EFinish Finish = Ink;
        bool bShadow = false;
        TArray<FTransform> Instances;
    };

    // Transient build data. Only the registered ISMs and their MIDs survive.
    struct FStation
    {
        UStaticMesh* Block;
        UStaticMesh* Drum;
        UStaticMesh* Puff;
        TArray<FBatch> Batches;

        void Shape(UStaticMesh* Mesh, EFinish Finish, FVector Center, FVector Size,
                   FRotator Rotation = FRotator::ZeroRotator, bool bShadow = false)
        {
            if (!Mesh)
            {
                return;
            }
            FBatch* Batch = Batches.FindByPredicate([=](const FBatch& Item)
            {
                return Item.Mesh == Mesh && Item.Finish == Finish && Item.bShadow == bShadow;
            });
            if (!Batch)
            {
                Batch = &Batches.AddDefaulted_GetRef();
                Batch->Mesh = Mesh;
                Batch->Finish = Finish;
                Batch->bShadow = bShadow;
            }
            Batch->Instances.Emplace(Rotation, Center, Size / 100.0);
        }

        void Box(EFinish Finish, FVector Center, FVector Size, double Yaw = 0, bool bShadow = false)
        {
            Shape(Block, Finish, Center, Size, FRotator(0, Yaw, 0), bShadow);
        }

        void Flush(ASkyArena& Owner, UMaterialInterface* Base)
        {
            UMaterialInstanceDynamic* Swatches[Count] = {};
            for (const FBatch& Batch : Batches)
            {
                auto* Group = NewPart<UInstancedStaticMeshComponent>(Owner, EComponentMobility::Static);
                Group->SetCanEverAffectNavigation(false);
                Group->SetCollisionEnabled(ECollisionEnabled::NoCollision);
                Group->SetGenerateOverlapEvents(false);
                Group->SetStaticMesh(Batch.Mesh);
                Group->SetCastShadow(Batch.bShadow);
                if (Base)
                {
                    auto*& Material = Swatches[Batch.Finish];
                    if (!Material)
                    {
                        Material = UMaterialInstanceDynamic::Create(Base, &Owner);
                        Material->SetVectorParameterValue(TEXT("Color"), Colors[Batch.Finish]);
                        Material->SetScalarParameterValue(TEXT("Roughness"), Batch.Finish == Steel ? 0.38f : 0.68f);
                    }
                    Group->SetMaterial(0, Material);
                }
                Group->AddInstances(Batch.Instances, false, false, false);
                Group->RegisterComponent();
            }
        }

        // Continuous collision slab under an expansion-jointed, painted deck.
        void MarkDeck()
        {
            for (int32 I = -6; I < 6; ++I)
            {
                for (int32 J = -5; J < 5; ++J)
                {
                    Box(Deck, FVector(I * 400 + 200, J * 400 + 200, -3), FVector(396, 396, 6));
                }
            }
            for (int32 S : Signs)
            {
                const EFinish Route = S > 0 ? Orange : Cyan;
                Box(Route, FVector(0, S * 1870, 0.4), FVector(4700, 18, 0.8));
                Box(White, FVector(2300 * S, 0, 0.4), FVector(10, 3700, 0.8));
                Box(Steel, FVector(0, S * 460, 0.4), FVector(3800, 150, 0.8));
                Box(Route, FVector(0, S * 540, 0.5), FVector(3800, 10, 1));
                Box(White, FVector(S * 270, 0, 0.5), FVector(8, 750, 1));
                for (int32 I = -4; I <= 4; ++I)
                {
                    Box(White, FVector(400 * I, S * 392, 1), FVector(120, 6, 0.6));
                }
                for (int32 T : Signs)
                {
                    // Branch line to the outside of each freight stack.
                    Box(Route, FVector(570 * T, S * 1060, 0.5), FVector(10, 1020, 1));
                    Box(Route, FVector(845 * T, S * 1400, 0.6), FVector(540, 10, 1.2));
                    for (int32 I = 0; I < 3; ++I)
                    {
                        for (int32 Arm : Signs)
                        {
                            Box(Route, FVector(T * (1190 + I * 85), S * 460 + Arm * 25, 1.3),
                                FVector(74, 16, 0.7), Arm * T * 44);
                            Box(White, FVector(T * 470 + Arm * 23, S * (950 + I * 85), 0.7),
                                FVector(66, 14, 1), -Arm * S * 44);
                        }
                    }
                    for (int32 I = 0; I < 7; ++I)
                    {
                        Box(Orange, FVector(T * (1320 + 76 * I), S * 1016, 0.6),
                            FVector(22, 72, 1), -35);
                    }
                }
            }
        }

        // Local U runs along a crate, V across it. Corner rails, raised
        // cargo ribs and lock plates share the same pattern on both axes.
        void Clad(const FPart& P)
        {
            const bool bTurn = P.Depth > P.Width;
            const double L = bTurn ? P.Depth : P.Width;
            const double D = bTurn ? P.Width : P.Depth;
            const double H = P.Height;
            const bool bWall = P.Kind == EPart::Screen;
            const bool bSmall = P.Kind == EPart::Case;
            const EFinish Stripe = (P.Y != 0 ? P.Y : P.X) > 0 ? Orange : Cyan;
            const EFinish Body = bWall ? Shell : (bSmall ? Steel : Stripe);
            auto Panel = [&](EFinish Tint, double U, double V, double Z,
                             double W, double B, double A, bool bCast = false)
            {
                Box(Tint, FVector(P.X + (bTurn ? V : U), P.Y + (bTurn ? U : V), Z),
                    FVector(W, B, A), bTurn ? 90 : 0, bCast);
            };

            Panel(Body, 0, 0, H * 0.5, L, D, H, true);
            Panel(Ink, 0, 0, 12, L + 3, D + 3, 24);
            Panel(Ink, 0, 0, H - 9, L + 3, D + 3, 16);
            Panel(bWall ? Stripe : Steel, 0, 0, H + 0.6, L - 64, D - 36, 1.2);
            for (int32 S : Signs)
            {
                Panel(Steel, S * (L * 0.5 - 13), 0, H * 0.5 + 0.5, 24, D + 6, H + 1);
                Panel(bWall ? Stripe : Shell, S * (L * 0.5 + 1), 0, H * 0.68, 2, D, 22);
                const double Face = S * (D * 0.5 + 1);
                if (bWall)
                {
                    Panel(Stripe, 0, Face, H * 0.72, L - 48, 2, 42);
                    Panel(Ink, 0, Face, H * 0.38, L * 0.5, 2, 60);
                    for (int32 K = -1; K <= 1; ++K)
                    {
                        Panel(Steel, 0, Face + S * 2, H * 0.38 + K * 15, L * 0.44, 3, 6);
                    }
                }
                else
                {
                    const int32 Ribs = bSmall ? 4 : 7;
                    for (int32 K = 1; K <= Ribs; ++K)
                    {
                        Panel(bSmall ? Ink : Steel, (L - 54) * (double(K) / (Ribs + 1) - 0.5),
                            Face, H * 0.5, 10, 2, H - 56);
                    }
                    Panel(Shell, -S * L * 0.25, Face + S * 2, H * 0.61, 68, 3, 36);
                    Panel(bSmall ? Stripe : Ink, -S * L * 0.25, Face + S * 4, H * 0.61, 42, 2, 12);
                }
            }
        }

        void BuildPart(const FPart& P)
        {
            const FVector Center(P.X, P.Y, P.Z + P.Height * 0.5);
            const FVector Size(P.Width, P.Depth, P.Height);
            switch (P.Kind)
            {
            case EPart::Fence:
                break;
            case EPart::Deck:
                Box(Ink, Center - FVector(0, 0, 6), Size, 0, true);
                MarkDeck();
                break;
            case EPart::Rail:
            {
                Box(Steel, Center, Size, 0, true);
                Box(Shell, FVector(P.X, P.Y, 98), FVector(P.Width + 2, P.Depth + 2, 18));
                const bool bSide = P.X != 0;
                const int32 N = bSide ? 5 : 6;
                for (int32 I = -N; I < N; ++I)
                {
                    const double Offset = (I + 0.5) * (bSide ? 400 : 390);
                    const FVector At(P.X + (bSide ? 0 : Offset), P.Y + (bSide ? Offset : 0), 0);
                    Box(Ink, At + FVector(0, 0, 55), FVector(48, 48, 110));
                    Box(At.Y < 0 ? Cyan : Orange, At + FVector(0, 0, 76), FVector(50, 50, 16));
                }
                break;
            }
            case EPart::Pylon:
                Box(Shell, Center, Size, 0, true);
                Box(Steel, FVector(P.X, 0, 48), FVector(264, 544, 96));
                Box(Ink, Center, FVector(266, 280, 478));
                for (int32 S : Signs)
                {
                    Box(S > 0 ? Orange : Cyan, FVector(P.X, S * 272, 285), FVector(56, 5, 380));
                    Box(White, FVector(P.X, S * 275, 415), FVector(34, 2, 56));
                    Box(Cyan, FVector(P.X + S * 134, 0, 270), FVector(3, 20, 300));
                }
                break;
            case EPart::Span:
                Box(Ink, Center, Size, 0, true);
                Box(Shell, FVector(0, 0, 600), FVector(1224, 544, 18));
                Box(Steel, FVector(0, 0, 489), FVector(1224, 544, 16));
                for (int32 S : Signs)
                {
                    Box(White, FVector(0, S * 178, 479), FVector(660, 24, 2));
                    Sign(S);
                }
                break;
            default:
                Clad(P);
                break;
            }
        }

        // Stencil made from horizontal runs, independent of fonts and locales.
        void Sign(int32 Side)
        {
            constexpr uint8 Glyphs[][5] = {
                {7,5,7,6,5}, {7,4,6,4,7}, {4,4,4,4,7}, {2,5,7,5,5},
                {5,5,2,2,2}, {0,0,0,0,0}, {7,5,5,5,7}, {7,5,7,1,7}
            };
            for (int32 G = 0; G < 8; ++G)
            {
                for (int32 Row = 0; Row < 5; ++Row)
                {
                    for (int32 Col = 0; Col < 3; ++Col)
                    {
                        const int32 Bits = Glyphs[G][Row];
                        if ((Bits & (4 >> Col)) == 0)
                        {
                            continue;
                        }
                        const int32 Start = Col;
                        while (Col < 2 && (Bits & (2 >> Col)) != 0)
                        {
                            ++Col;
                        }
                        Box(G < 5 ? White : (Side > 0 ? Orange : Cyan),
                            FVector(Side * (G * 64 + (Start + Col) * 8 - 240), Side * 271, 576 - Row * 16),
                            FVector((Col - Start + 1) * 16, 2, 16));
                    }
                }
            }
        }

        // A vertical receiving loop. Its plane is perpendicular to the radial
        // direction, so the silhouette stays readable from the station.
        void Receiver(FVector Origin, double Yaw, double Radius, EFinish Band)
        {
            const FRotator Facing(0, Yaw, 0);
            for (int32 I = 0; I < 24; ++I)
            {
                const double Angle = I * 15.0;
                const FRotator Tilt(0, Yaw, Angle);
                Shape(Block, I % 6 < 2 ? Band : Shell,
                    Origin + Tilt.RotateVector(FVector(0, 0, Radius)),
                    FVector(0.21, 0.27, 0.13) * Radius, Tilt);
            }
            Shape(Drum, Steel, Origin, FVector(0.46, 0.46, 0.56) * Radius, FRotator(0, Yaw + 90, 90));
            Shape(Block, Ink, Origin, FVector(0.14, 0.12, 2.0) * Radius, Facing);
        }

        void Skyline()
        {
            // Beacon above the concourse, then two distinct navigation landmarks.
            Shape(Drum, Steel, FVector(0, 0, 649), FVector(390, 390, 78));
            Shape(Drum, Orange, FVector(0, 0, 700), FVector(330, 330, 24));
            Receiver(FVector(0, 0, 910), 90, 208, Cyan);
            for (int32 S : Signs)
            {
                const FVector At(S * 1650, S * 8650, 0);
                Shape(Drum, Steel, At, FVector(1100, 1100, 6300));
                Shape(Drum, Shell, At, FVector(1220, 1220, 4300));
                Shape(Drum, Ink, At + FVector(0, 0, 2840), FVector(2400, 2400, 270));
                Shape(Drum, Shell, At + FVector(0, 0, 3020), FVector(2500, 2500, 104));
                if (S == 1)
                {
                    Receiver(At + FVector(0, 0, 4350), 78, 1280, Orange);
                }
                else
                {
                    for (int32 Mast = -1; Mast <= 1; ++Mast)
                    {
                        const FVector Foot = At + FVector(Mast * 780, 0, 3100);
                        const double Height = Mast == 0 ? 3000 : 1800;
                        Box(Shell, Foot + FVector(0, 0, Height * 0.5), FVector(350, 480, Height));
                        Box(Cyan, Foot + FVector(0, 0, Height - 300), FVector(370, 500, 420));
                        Shape(Drum, Ink, Foot + FVector(0, 0, Height + 400), FVector(64, 64, 800));
                    }
                }
                for (int32 I = 0; I < 4; ++I)
                {
                    const FVector Base(S * (7800 + I * 1450), S * (3400 - I * 2600), -3200);
                    const double Height = 4000 + (I * 1771 % 3100);
                    Box(Steel, Base + FVector(0, 0, Height * 0.5), FVector(940, 920, Height));
                    Box(Shell, Base + FVector(0, 0, Height - 660), FVector(1280, 1140, 1280));
                    Box(S > 0 ? Orange : Cyan, Base + FVector(0, 0, Height - 350), FVector(1300, 1160, 170));
                    Shape(Drum, Ink, Base + FVector(0, 0, Height + 450), FVector(80, 80, 900));
                }
            }

            // Opaque, overlapping banks below the horizon. No volumetric
            // cloud pass, particle simulation, shadow maps or collision.
            FRandomStream Stream(909);
            Shape(Drum, Cloud, FVector(0, 0, -2500), FVector(96000, 96000, 450));
            for (int32 I = 0; I < 36; ++I)
            {
                const FRotator Azimuth(0, I * 137.5, 0);
                const double Range = Stream.FRandRange(5200.f, 22800.f);
                const FVector Bank = Azimuth.Vector() * Range;
                for (int32 J = -2; J <= 2; ++J)
                {
                    const double Width = Stream.FRandRange(3800.f, 7400.f);
                    const double Top = Stream.FRandRange(-1200.f, -320.f);
                    const FVector Offset(J * 740, J * 1740, Top - 1260);
                    Shape(Puff, Cloud, Bank + Azimuth.RotateVector(Offset), FVector(Width, Width, 2520));
                }
            }
        }
    };
}

ASkyArena::ASkyArena()
{
    PrimaryActorTick.bCanEverTick = false;
    bReplicates = true;
    bAlwaysRelevant = true;
    SetReplicateMovement(false);
    USceneComponent* Frame = CreateDefaultSubobject<USceneComponent>(TEXT("Station"));
    Frame->SetMobility(EComponentMobility::Static);
    SetRootComponent(Frame);

    static ConstructorHelpers::FObjectFinder<UStaticMesh> BoxAsset(TEXT("/Engine/BasicShapes/Cube.Cube"));
    static ConstructorHelpers::FObjectFinder<UStaticMesh> TubeAsset(TEXT("/Engine/BasicShapes/Cylinder.Cylinder"));
    static ConstructorHelpers::FObjectFinder<UStaticMesh> BallAsset(TEXT("/Engine/BasicShapes/Sphere.Sphere"));
    static ConstructorHelpers::FObjectFinder<UMaterialInterface> BaseAsset(
        TEXT("/Engine/BasicShapes/BasicShapeMaterial.BasicShapeMaterial"));
    Cube = BoxAsset.Object;
    Cylinder = TubeAsset.Object;
    Sphere = BallAsset.Object;
    Paint = BaseAsset.Object;
}

void ASkyArena::BeginPlay()
{
    Super::BeginPlay();
    const bool bVisuals = GetNetMode() != NM_DedicatedServer;
    SkyRelay::FStation Station{ Cube.Get(), Cylinder.Get(), Sphere.Get(), {} };
    for (const SkyRelay::FPart& Template : SkyRelay::Layout)
    {
        for (int32 XSign : SkyRelay::Signs)
        {
            for (int32 YSign : SkyRelay::Signs)
            {
                if ((Template.X == 0 && XSign < 0) || (Template.Y == 0 && YSign < 0))
                {
                    continue;
                }
                SkyRelay::FPart Part = Template;
                Part.X *= XSign;
                Part.Y *= YSign;
                SkyRelay::AddCollision(*this, Part);
                if (bVisuals)
                {
                    Station.BuildPart(Part);
                }
            }
        }
    }
    if (bVisuals)
    {
        Station.Skyline();
        Station.Flush(*this, Paint.Get());
        SkyRelay::AddDaylight(*this);
    }
}

TArray<FTransform> ASkyArena::GetStarts()
{
    // Alternating opposite starts. Face an exit to either side of the baffle.
    return {
        FTransform(FRotator(0, -163, 0), FVector( 2090,  1620, 100)),
        FTransform(FRotator(0,   17, 0), FVector(-2090, -1620, 100)),
        FTransform(FRotator(0,  -17, 0), FVector(-2090,  1620, 100)),
        FTransform(FRotator(0,  163, 0), FVector( 2090, -1620, 100)),
        FTransform(FRotator(0,  138, 0), FVector( 2100,     0, 100)),
        FTransform(FRotator(0,  -42, 0), FVector(-2100,     0, 100)),
        FTransform(FRotator(0,  -42, 0), FVector(    0,  1700, 100)),
        FTransform(FRotator(0,  138, 0), FVector(    0, -1700, 100))
    };
}

TArray<FVector> ASkyArena::GetWaypoints()
{
    // Visibility graph anchors on both sides of each choke. Axial points
    // bridge the four quarters through the open underpass.
    TArray<FVector> Points;
    Points.Reserve(53);
    Points.Emplace(0, 0, 100);
    for (int32 S : SkyRelay::Signs)
    {
        Points.Emplace(S * 755, 0, 100);
        Points.Emplace(S * 1285, 0, 100);
        Points.Emplace(0, S * 460, 100);
        Points.Emplace(0, S * 1010, 100);
        for (int32 T : SkyRelay::Signs)
        {
            Points.Emplace(S * 510, T * 1650, 100);
            Points.Emplace(S * 510, T * 1230, 100);
            Points.Emplace(S * 1110, T * 1230, 100);
            Points.Emplace(S * 1110, T * 1610, 100);
            Points.Emplace(S * 1990, T * 1510, 100);
            Points.Emplace(S * 1990, T * 935, 100);
            Points.Emplace(S * 1830, T * 935, 100);
            Points.Emplace(S * 1830, T * 440, 100);
            Points.Emplace(S * 1285, T * 460, 100);
            Points.Emplace(S * 755, T * 460, 100);
            Points.Emplace(S * 510, T * 1010, 100);
        }
    }
    return Points;
}
