#include "SkyHUD.h"

#include "SkyCharacter.h"
#include "SkyMatch.h"
#include "Engine/Canvas.h"
#include "Engine/Engine.h"
#include "Engine/Font.h"
#include "Engine/World.h"
#include "InputKeyEventArgs.h"
#include "Kismet/GameplayStatics.h"
#include "Kismet/KismetSystemLibrary.h"
#include "TimerManager.h"

namespace SkyDisplay
{
    const FName Entry(TEXT("/Engine/Maps/Entry"));
    const FLinearColor Navy(.008f, .024f, .054f);
    const FLinearColor Panel(.008f, .024f, .054f, .91f);
    const FLinearColor Steel(.038f, .088f, .145f);
    const FLinearColor Ivory(.985f, .97f, .88f);
    const FLinearColor Mist(.54f, .74f, .83f);
    const FLinearColor Cyan(.06f, .92f, 1.f);
    const FLinearColor Orange(1.f, .29f, .045f);

    // Only a complete numeric endpoint may reach ClientTravel. No URL options or commands.
    constexpr bool ValidEndpoint(const TCHAR* Cursor)
    {
        for (int32 Part = 0; Part < 5; ++Part)
        {
            const bool bPort = Part == 4;
            int32 Value = 0;
            int32 Digits = 0;
            while (*Cursor >= '0' && *Cursor <= '9')
            {
                if (++Digits > (bPort ? 5 : 3)) return false;
                Value = Value * 10 + (*Cursor++ - '0');
            }
            if (!Digits) return false;
            if (bPort) return !*Cursor && Value > 0 && Value <= 65535;
            if (Value > 255) return false;
            if (Part == 3 && !*Cursor) return true;
            if (*Cursor++ != (Part == 3 ? ':' : '.')) return false;
        }
        return false;
    }

    int32 Digit(const FKey& Key)
    {
        static const FKey Row[] = {EKeys::Zero, EKeys::One, EKeys::Two, EKeys::Three, EKeys::Four,
            EKeys::Five, EKeys::Six, EKeys::Seven, EKeys::Eight, EKeys::Nine};
        static const FKey Pad[] = {EKeys::NumPadZero, EKeys::NumPadOne, EKeys::NumPadTwo,
            EKeys::NumPadThree, EKeys::NumPadFour, EKeys::NumPadFive, EKeys::NumPadSix,
            EKeys::NumPadSeven, EKeys::NumPadEight, EKeys::NumPadNine};
        for (int32 I = 0; I < 10; ++I)
        {
            if (Key == Row[I] || Key == Pad[I]) return I;
        }
        return INDEX_NONE;
    }

    FString DisplayName(FString Name)
    {
        Name.ReplaceInline(TEXT("\r"), TEXT(" "));
        Name.ReplaceInline(TEXT("\n"), TEXT(" "));
        Name.ReplaceInline(TEXT("\t"), TEXT(" "));
        return Name.Left(64);
    }
}

void ASkyController::BeginPlay()
{
    Super::BeginPlay();
    if (!IsLocalPlayerController() || !GEngine) return;

    SetInputMode(FInputModeGameOnly());
    GEngine->OnNetworkFailure().AddUObject(this, &ASkyController::NetworkFailed);
    GEngine->OnTravelFailure().AddUObject(this, &ASkyController::TravelFailed);

    UWorld* World = GetWorld();
    if (World->URL.HasOption(TEXT("skyerror")) || World->URL.HasOption(TEXT("closed")) ||
        World->URL.HasOption(TEXT("failed")))
    {
        Notice = TEXT("Connection ended. Check the host and try again.");
    }
    // A listen driver may have failed during map load, before this controller existed.
    if (World->URL.HasOption(TEXT("listen")) && GetNetMode() == NM_Standalone)
    {
        QueueRecovery(World);
    }
}

void ASkyController::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
    if (GEngine)
    {
        GEngine->OnNetworkFailure().RemoveAll(this);
        GEngine->OnTravelFailure().RemoveAll(this);
    }
    Super::EndPlay(EndPlayReason);
}

void ASkyController::NetworkFailed(UWorld* FailedWorld, UNetDriver*, ENetworkFailure::Type Reason, const FString&)
{
    // A departing remote player must never take down the host's match.
    if (GetNetMode() == NM_ListenServer && Reason != ENetworkFailure::NetDriverListenFailure &&
        Reason != ENetworkFailure::NetDriverCreateFailure) return;

    QueueRecovery(FailedWorld);
}

void ASkyController::TravelFailed(UWorld* FailedWorld, ETravelFailure::Type, const FString&)
{
    QueueRecovery(FailedWorld);
}

void ASkyController::QueueRecovery(UWorld* FailedWorld)
{
    if (bRecovering || (FailedWorld && FailedWorld != GetWorld())) return;
    if (!FailedWorld && !bConnecting && !bLeaving && GetNetMode() != NM_Client) return;

    // Defer travel until the failing net driver has finished dispatching callbacks.
    bRecovering = true;
    GetWorldTimerManager().SetTimerForNextTick(this, &ASkyController::ReturnToLobby);
}

void ASkyController::ReturnToLobby()
{
    if (bMenuOpen) SetMenuOpen(false);
    bConnecting = false;
    bLeaving = true;
    // Absolute travel deliberately drops play, listen and all inherited server URL options.
    UGameplayStatics::OpenLevel(this, SkyDisplay::Entry, true, bRecovering ? TEXT("skyerror") : TEXT(""));
}

void ASkyController::SetMenuOpen(bool bOpen)
{
    if (bMenuOpen == bOpen) return;
    bMenuOpen = bOpen;
    Selection = 0;
    FlushPressedKeys();
    SetIgnoreLookInput(bOpen);
    SetIgnoreMoveInput(bOpen);
    if (bOpen && GetNetMode() == NM_Standalone)
    {
        bPausedLocally = UGameplayStatics::SetGamePaused(this, true);
    }
    else if (!bOpen && bPausedLocally)
    {
        UGameplayStatics::SetGamePaused(this, false);
        bPausedLocally = false;
    }
}

void ASkyController::EditAddress(const FKey& Key)
{
    Notice.Reset();
    if (Key == EKeys::Escape)
    {
        bEditingAddress = false;
    }
    else if (Key == EKeys::Enter)
    {
        if (!SkyDisplay::ValidEndpoint(*Address))
        {
            Notice = TEXT("Use four numbers (0-255) and optional port (1-65535).");
            return;
        }
        bConnecting = true;
        ClientTravel(Address, TRAVEL_Absolute);
    }
    else if (Key == EKeys::BackSpace)
    {
        if (!Address.IsEmpty()) Address.LeftChopInline(1);
    }
    else if (Key == EKeys::Delete)
    {
        Address.Reset();
    }
    else if (Address.Len() < 21)
    {
        const int32 N = SkyDisplay::Digit(Key);
        if (N != INDEX_NONE) Address.AppendChar(static_cast<TCHAR>('0' + N));
        else if (Key == EKeys::Period || Key == EKeys::Decimal) Address.AppendChar('.');
        else if ((Key == EKeys::Semicolon || Key == EKeys::SpaceBar) && !Address.Contains(TEXT(":")))
            Address.AppendChar(':');
    }
}

void ASkyController::ActivateOption(bool bInLobby)
{
    if (!bInLobby)
    {
        if (Selection == 0) SetMenuOpen(false);
        else ReturnToLobby();
        return;
    }

    Notice.Reset();
    if (Selection < 2)
    {
        bLeaving = true;
        UGameplayStatics::OpenLevel(this, SkyDisplay::Entry, true,
            Selection == 0 ? TEXT("play=1?bots=3") : TEXT("play=1?bots=3?listen"));
    }
    else if (Selection == 2)
    {
        bEditingAddress = true;
    }
    else
    {
        UKismetSystemLibrary::QuitGame(this, this, EQuitPreference::Quit, false);
    }
}

bool ASkyController::InputKey(const FInputKeyEventArgs& Params)
{
    const ASkyGameState* State = GetWorld() ? GetWorld()->GetGameState<ASkyGameState>() : nullptr;
    if (!State || !IsLocalPlayerController()) return Super::InputKey(Params);

    const FKey& Key = Params.Key;
    const bool bPressed = Params.Event == IE_Pressed;
    if (bLeaving || bRecovering) return true;
    if (bConnecting)
    {
        if (bPressed && Key == EKeys::Escape) ReturnToLobby();
        return true;
    }
    if (State->bLobby && bEditingAddress)
    {
        if (bPressed || (Key == EKeys::BackSpace && Params.Event == IE_Repeat)) EditAddress(Key);
        return true;
    }
    if (!State->bLobby && (Key == EKeys::Escape || Key == EKeys::P))
    {
        if (bPressed) SetMenuOpen(!bMenuOpen);
        return true;
    }
    if (!State->bLobby && !bMenuOpen) return Super::InputKey(Params);

    // Preserve releases for actions started before opening the live multiplayer menu.
    if (Params.Event == IE_Released && bMenuOpen) return Super::InputKey(Params);
    if (!bPressed) return true;

    const int32 Count = State->bLobby ? 4 : 2;
    const int32 Shortcut = SkyDisplay::Digit(Key);
    if (Key == EKeys::Up || Key == EKeys::W) Selection = (Selection + Count - 1) % Count;
    else if (Key == EKeys::Down || Key == EKeys::S) Selection = (Selection + 1) % Count;
    else if (Key == EKeys::Enter || (Shortcut >= 1 && Shortcut <= Count))
    {
        if (Shortcut >= 1) Selection = Shortcut - 1;
        ActivateOption(State->bLobby);
    }
    return true;
}

// Canvas coordinates use a centered 1280 x 720 safe area, extended to the actual aspect ratio.
void ASkyHUD::Box(float X, float Y, float Width, float Height, FLinearColor Tint)
{
    DrawRect(Tint, (X + HalfWidth) * Unit, (Y + HalfHeight) * Unit, Width * Unit, Height * Unit);
}

void ASkyHUD::Stroke(float X, float Y, float EndX, float EndY, float Width, FLinearColor Tint)
{
    DrawLine((X + HalfWidth) * Unit, (Y + HalfHeight) * Unit,
             (EndX + HalfWidth) * Unit, (EndY + HalfHeight) * Unit, Tint, FMath::Max(1.f, Width * Unit));
}

void ASkyHUD::Label(const FString& Value, float X, float Y, float Height, FLinearColor Tint,
                    float Align, float MaxWidth)
{
    if (Value.IsEmpty()) return;
    UFont* Font = UEngine::GetLargeFont();
    float W = 0.f, H = 0.f;
    GetTextSize(Value, W, H, Font, 1.f);
    if (H <= 0.f || W <= 0.f) return;
    float Factor = Height / H;
    if (MaxWidth > 0.f) Factor = FMath::Min(Factor, MaxWidth / W);
    DrawText(Value, Tint, (HalfWidth + X - Align * W * Factor) * Unit,
             (HalfHeight + Y - H * Factor * .5f) * Unit, Font, Factor * Unit, false);
}

void ASkyHUD::DrawHUD()
{
    Super::DrawHUD();
    const ASkyController* PC = Cast<ASkyController>(GetOwningPlayerController());
    if (!Canvas || Canvas->SizeX <= 0 || Canvas->SizeY <= 0 || !PC) return;
    Unit = FMath::Min(Canvas->SizeX / 1280.f, Canvas->SizeY / 720.f);
    HalfWidth = Canvas->SizeX / (2.f * Unit);
    HalfHeight = Canvas->SizeY / (2.f * Unit);

    const ASkyGameState* State = GetWorld()->GetGameState<ASkyGameState>();
    if (!State || PC->bLeaving || PC->bRecovering)
    {
        Box(-HalfWidth, -HalfHeight, HalfWidth * 2, HalfHeight * 2, SkyDisplay::Navy);
        Label(TEXT("SKYBREAK   /   LOADING"), 0, 0, 26, SkyDisplay::Cyan, .5f);
        return;
    }
    if (State->bLobby)
    {
        DrawLobby(*PC);
        return;
    }

    DrawMatch(*PC, *State);
    if (PC->bMenuOpen) DrawMenu(*PC, false);
    else if (State->bFinished || PC->IsInputKeyDown(EKeys::Tab)) DrawBoard(*PC, *State);
}

void ASkyHUD::DrawLobby(const ASkyController& PC)
{
    using namespace SkyDisplay;
    // A travel poster built entirely from Canvas primitives. No lobby camera or level art required.
    const FLinearColor Blue(.08f, .43f, .77f);
    const FLinearColor Haze(.48f, .84f, .98f);
    Box(-HalfWidth, -HalfHeight, 2 * HalfWidth, 2 * HalfHeight, Blue);
    for (int32 I = 0; I < 42; ++I)
    {
        Box(-HalfWidth, -334.f + I * 12, 2 * HalfWidth, 13, FMath::Lerp(Blue, Haze, I / 41.f));
    }
    for (int32 I = -80; I < 80; I += 2)
    {
        const float Radius = FMath::Sqrt(6400.f - FMath::Square(I + .5f));
        Box(367 - Radius, -138.f + I, Radius * 2, 2.2f, Ivory);
    }
    Stroke(10, -78, 505, -HalfHeight, 2, Ivory);
    Stroke(15, -72, 510, -HalfHeight + 6, 1, Haze);

    Box(-HalfWidth, 150, HalfWidth * 2, HalfHeight - 150, Ivory);
    const float T = static_cast<float>(GetWorld()->GetRealTimeSeconds());
    for (int32 I = 0; I < 20; ++I)
    {
        const float X = -220 + FMath::Fmod(I * 317.f + T * (3 + I % 3), HalfWidth + 230);
        Box(X, 75.f + (I * 37) % 110, 115.f + (I * 53) % 230, 8.f + I % 6 * 6, Ivory);
    }

    // Relay mast, guy wires and the cantilevered landing pad.
    Stroke(250, -162, 61, 236, 2, Steel);
    Stroke(250, -162, 465, 236, 2, Steel);
    Box(246, -246, 8, 410, Navy);
    Box(231, -182, 38, 270, Ivory);
    Box(255, -182, 14, 270, Steel);
    Box(237, -188, 26, 9, Orange);
    Box(244, -249, 12, 8, Orange);
    for (int32 I = 0; I < 3; ++I)
    {
        Box(198, -99.f + I * 38, 104, 10, Steel);
        Box(198, -99.f + I * 38, 21, 10, Orange);
    }
    Box(99, 40, 288, 22, Navy);
    Box(135, 62, 223, 116, Steel);
    Box(135, 68, 213, 22, Cyan);
    Box(135, 98, 84, 80, Ivory);
    Box(219, 98, 16, 80, Orange);
    Label(TEXT("09"), 177, 136, 48, Navy, .5f);
    Box(24, 174, HalfWidth - 24, 13, Orange);
    Box(24, 187, HalfWidth - 24, 45, Navy);
    Box(95, 232, HalfWidth - 95, HalfHeight - 232, Steel);
    for (int32 I = 0; I < 7; ++I)
        Stroke(156.f + I * 76, 232, 43.f + I * 76, 390, 24, Navy);
    Label(TEXT("RELAY   /   09"), 53, 208, 21, Ivory);
    Label(TEXT("FREE FOR ALL     /     05:00     /     12 KILLS"), 595, 208, 17, Cyan, 1.f, 338);

    Box(-HalfWidth, -HalfHeight, HalfWidth - 49, 2 * HalfHeight, Navy);
    Box(-53, -HalfHeight, 4, 2 * HalfHeight, Cyan);
    Stroke(-573, -245, -548, -282, 8, Cyan);
    Stroke(-555, -245, -530, -282, 8, Orange);
    Label(TEXT("RELAY NINE    /    FFA    /    8 PLAYERS"), -505, -264, 18, Mist);
    Label(TEXT("SKYBREAK"), -581, -182, 94, Ivory, 0, 479);
    DrawMenu(PC, true);
}

void ASkyHUD::DrawMenu(const ASkyController& PC, bool bInLobby)
{
    using namespace SkyDisplay;
    const float X = bInLobby ? -575.f : -230.f;
    if (!bInLobby)
    {
        Box(-HalfWidth, -HalfHeight, HalfWidth * 2, HalfHeight * 2, FLinearColor(0, .013f, .04f, .62f));
        Box(-264, -183, 528, 366, Navy);
        Box(-264, -183, 528, 4, Orange);
        Label(PC.bPausedLocally ? TEXT("PAUSED") : TEXT("MATCH IN PROGRESS"), X, -128, 35, Ivory);
        Label(PC.GetNetMode() == NM_ListenServer ? TEXT("Leaving will disconnect all players.") :
              PC.bPausedLocally ? TEXT("Solo   /   Relay Nine") : TEXT("The match continues while this menu is open."),
              X, -83, 19, Mist, 0, 450);
    }
    if (bInLobby && PC.bEditingAddress)
    {
        Label(PC.bConnecting ? TEXT("CONNECTING ...") : TEXT("JOIN   /   SERVER IPv4"), X, -54, 22, Cyan);
        Box(X, -21, 460, 68, Steel);
        Box(X, 44, 460, 3, Cyan);
        const bool bCaret = !PC.bConnecting && FMath::Fmod(static_cast<float>(GetWorld()->GetRealTimeSeconds()), 1.f) < .6f;
        Label(PC.Address + (bCaret ? TEXT("_") : TEXT("")), X + 15, 12, 32, Ivory, 0, 430);
        if (!PC.bConnecting)
        {
            Label(TEXT("Example   192.168.1.12:7777"), X, 83, 21, Mist);
            Label(TEXT("SPACE   add port     BACKSPACE   erase     DEL   clear"), X, 125, 18, Mist, 0, 460);
        }
        Label(PC.bConnecting ? TEXT("ESC   cancel") : TEXT("ENTER   connect       ESC   back"), X, 278, 20, Ivory);
    }
    else
    {
        static const TCHAR* const Main[] = {TEXT("SOLO"), TEXT("HOST GAME"), TEXT("JOIN BY IP"), TEXT("QUIT")};
        static const TCHAR* const Pause[] = {TEXT("RESUME"), TEXT("MAIN MENU")};
        for (int32 I = 0; I < (bInLobby ? 4 : 2); ++I)
        {
            const bool bSelected = I == PC.Selection;
            const float Y = (bInLobby ? -62.f : -14.f) + I * 70;
            Box(X, Y - 28, 460, 56, bSelected ? Ivory : Steel);
            Box(X, Y - 28, 6, 56, bSelected ? Orange : Cyan);
            Label(FString::Printf(TEXT("0%d"), I + 1), X + 23, Y, 17, bSelected ? Steel : Mist);
            Label(bInLobby ? Main[I] : Pause[I], X + 75, Y, 25, bSelected ? Navy : Ivory);
            if (bSelected) Label(TEXT(">"), X + 426, Y, 27, Navy);
        }
        if (bInLobby)
        {
            static const TCHAR* const Hints[] = {TEXT("Offline match with 3 bots."), TEXT("Listen server with 3 bots. Share your IP to invite players."),
                TEXT("Connect directly to a host."), TEXT("Exit Skybreak.")};
            Label(PC.Notice.IsEmpty() ? FString(Hints[PC.Selection]) : PC.Notice, X, 214, 19,
                  PC.Notice.IsEmpty() ? Mist : Orange, 0, 460);
        }
        Label(TEXT("UP / DOWN   select      ENTER   confirm"), X, bInLobby ? 278.f : 131.f, 18, Mist);
    }
    if (bInLobby && PC.bEditingAddress) Label(PC.Notice, X, 207, 19, Orange, 0, 460);
}

void ASkyHUD::DrawMatch(const ASkyController& PC, const ASkyGameState& State)
{
    using namespace SkyDisplay;
    const ASkyPlayerState* Local = PC.GetPlayerState<ASkyPlayerState>();
    const int32 Seconds = FMath::Max(0, State.SecondsLeft);
    const float Top = 22 - HalfHeight;
    Box(-202, Top, 404, 54, Panel);
    Box(-202, Top, 4, 54, Cyan);
    Box(198, Top, 4, 54, Orange);
    Label(FString::Printf(TEXT("FFA    /    R%02d"), State.RoundNumber), -130, Top + 27, 18, Mist, .5f, 110);
    Label(FString::Printf(TEXT("%02d:%02d"), Seconds / 60, Seconds % 60),
          0, Top + 27, 37, Seconds <= 30 ? Orange : Ivory, .5f, 120);
    Label(FString::Printf(TEXT("%d / 12   KILLS"), Local ? Local->Kills : 0),
          130, Top + 27, 18, Cyan, .5f, 110);

    const double Now = GetWorld()->GetTimeSeconds();
    if (Feed != State.LastElimination)
    {
        Feed = State.LastElimination;
        FeedTime = Now;
    }
    if (!Feed.IsEmpty() && Now - FeedTime < 4.0)
    {
        Box(HalfWidth - 370, Top, 342, 35, Panel);
        Box(HalfWidth - 31, Top, 3, 35, Orange);
        Label(DisplayName(Feed), HalfWidth - 46, Top + 17, 18, Ivory, 1, 307);
    }
    Box(28 - HalfWidth, Top, 224, 35, Panel);
    Label(TEXT("TAB   scores    ESC / P   menu"), 44 - HalfWidth, Top + 17, 17, Mist, 0, 195);
    if (State.bFinished) return;

    ASkyCharacter* Soldier = Cast<ASkyCharacter>(PC.GetPawn());
    if (TrackedPawn.Get() != Soldier)
    {
        TrackedPawn = Soldier;
        PreviousHealth = Soldier ? Soldier->Health : 0;
        DamageTime = -1.0;
    }
    if (!Soldier || Soldier->Health <= 0)
    {
        Box(-160, 95, 320, 48, Panel);
        Label(TEXT("RESPAWNING ..."), 0, 119, 23, Ivory, .5f);
        return;
    }
    if (Soldier->Health < PreviousHealth) DamageTime = Now;
    PreviousHealth = Soldier->Health;
    DrawVitals(*Soldier);
}

void ASkyHUD::DrawVitals(const ASkyCharacter& Soldier)
{
    using namespace SkyDisplay;
    const double Now = GetWorld()->GetTimeSeconds();
    if (Now - DamageTime < .42)
    {
        const float Fade = 1.f - static_cast<float>((Now - DamageTime) / .42);
        for (int32 I = 0; I < 9; ++I)
        {
            const FLinearColor Red(1.f, .045f, .01f, Fade * (9 - I) * .065f);
            const float Inset = I * 8.f;
            Box(-HalfWidth + Inset, -HalfHeight, 8, HalfHeight * 2, Red);
            Box(HalfWidth - Inset - 8, -HalfHeight, 8, HalfHeight * 2, Red);
            Box(-HalfWidth, Inset - HalfHeight, HalfWidth * 2, 8, Red);
            Box(-HalfWidth, HalfHeight - Inset - 8, HalfWidth * 2, 8, Red);
        }
    }

    const float X = 30 - HalfWidth;
    const float Y = HalfHeight - 109;
    const FLinearColor HealthColor = Soldier.Health <= 30 ? Orange : Cyan;
    Box(X, Y, 256, 80, Panel);
    Box(X + 16, Y + 26, 20, 6, HealthColor);
    Box(X + 23, Y + 19, 6, 20, HealthColor);
    Label(FString::FromInt(Soldier.Health), X + 49, Y + 29, 41, Ivory);
    Label(TEXT("HEALTH"), X + 240, Y + 31, 17, HealthColor, 1);
    Box(X + 16, Y + 58, 224, 8, Steel);
    Box(X + 16, Y + 58, 2.24f * FMath::Clamp(Soldier.Health, 0, 100), 8, HealthColor);
    for (int32 I = 1; I < 10; ++I) Box(X + 15 + I * 22.4f, Y + 58, 2, 8, Navy);

    const bool bShotgun = Soldier.WeaponIndex == 1;
    const bool bLow = Soldier.Ammo <= (bShotgun ? 1 : 5);
    const float Right = HalfWidth - 30;
    Box(Right - 256, Y, 256, 80, Panel);
    Box(Right - 4, Y, 4, 80, bLow ? Orange : Cyan);
    Label(bShotgun ? TEXT("02   SHOTGUN") : TEXT("01   RIFLE"), Right - 238, Y + 23, 17, Mist, 0, 116);
    Label(FString::FromInt(Soldier.Ammo), Right - 78, Y + 40, 45, bLow ? Orange : Ivory, 1, 56);
    Label(FString::Printf(TEXT("/ %d"), Soldier.Reserve), Right - 16, Y + 48, 19, Mist, 1, 54);
    Label(Soldier.bReloading ? TEXT("RELOADING") : Soldier.Ammo == 0 ? TEXT("EMPTY") :
          Soldier.bAiming ? TEXT("AIMING") : TEXT("READY"), Right - 238, Y + 55, 17,
          Soldier.bReloading || Soldier.Ammo == 0 ? Orange : Cyan);

    const float Gap = (bShotgun ? 15.f : 7.f) * (Soldier.bAiming ? .58f : 1.f);
    const double HitAge = Now - Soldier.LastHitTime;
    const bool bHit = HitAge >= 0 && HitAge < .20;
    for (float Sign : {-1.f, 1.f})
    {
        const float A = Sign * Gap, B = Sign * (Gap + 7);
        Stroke(A, 0, B, 0, 4, Panel);
        Stroke(0, A, 0, B, 4, Panel);
        Stroke(A, 0, B, 0, 2, Ivory);
        Stroke(0, A, 0, B, 2, Ivory);
        if (bHit)
        {
            for (float Side : {-1.f, 1.f})
            {
                Stroke(7 * Sign, 7 * Side, 14 * Sign, 14 * Side, 5, Navy);
                Stroke(7 * Sign, 7 * Side, 14 * Sign, 14 * Side, 3, Orange);
            }
        }
    }
    Box(-2, -2, 4, 4, Navy);
    Box(-1, -1, 2, 2, bHit ? Orange : Cyan);
}

void ASkyHUD::DrawBoard(const ASkyController& PC, const ASkyGameState& State)
{
    using namespace SkyDisplay;
    TArray<const ASkyPlayerState*, TInlineAllocator<8>> Players;
    for (APlayerState* Player : State.PlayerArray)
    {
        if (const ASkyPlayerState* SkyPlayer = Cast<ASkyPlayerState>(Player))
            Players.Add(SkyPlayer);
    }
    Players.Sort([](const ASkyPlayerState& A, const ASkyPlayerState& B)
    {
        if (A.Kills != B.Kills) return A.Kills > B.Kills;
        if (A.Deaths != B.Deaths) return A.Deaths < B.Deaths;
        return A.GetPlayerId() < B.GetPlayerId();
    });

    Box(-375, -251, 750, 510, Panel);
    Box(-375, -251, 750, 5, State.bFinished ? Orange : Cyan);
    Label(State.bFinished ? TEXT("ROUND OVER") : TEXT("SCOREBOARD"), -343, -206, 32, Ivory);
    const FString Heading = State.bFinished ? DisplayName(State.Winner) : TEXT("FIRST TO 12");
    Label(Heading, 343, -206, 25, State.bFinished ? Orange : Cyan, 1, 370);
    Label(TEXT("RANK"), -343, -153, 16, Mist);
    Label(TEXT("PLAYER"), -252, -153, 16, Mist);
    Label(TEXT("KILLS"), 194, -153, 16, Mist, 1);
    Label(TEXT("DEATHS"), 334, -153, 16, Mist, 1);

    const ASkyPlayerState* Local = PC.GetPlayerState<ASkyPlayerState>();
    for (int32 I = 0; I < FMath::Min(Players.Num(), 8); ++I)
    {
        const ASkyPlayerState& Player = *Players[I];
        const bool bSelf = Local == &Player;
        const float Y = -114 + I * 42.f;
        Box(-353, Y - 19, 706, 38, bSelf ? Cyan : Steel);
        const FLinearColor Ink = bSelf ? Navy : Ivory;
        Label(FString::Printf(TEXT("%02d"), I + 1), -339, Y, 19, Ink);
        Label(DisplayName(Player.GetPlayerName()), -252, Y, 21, Ink, 0, 290);
        if (bSelf) Label(TEXT("YOU"), 98, Y, 16, Navy, 1);
        Label(FString::FromInt(Player.Kills), 194, Y, 22, Ink, 1);
        Label(FString::FromInt(Player.Deaths), 334, Y, 22, Ink, 1);
    }
    Label(TEXT("RELAY NINE     /     FREE FOR ALL"), -343, 231, 16, Mist);
    Label(TEXT("ESC   menu"), 343, 231, 16, Mist, 1);
}
