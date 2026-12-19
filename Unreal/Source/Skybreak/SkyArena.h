#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "SkyArena.generated.h"

class UMaterialInterface;
class UStaticMesh;

// Spawn once at the world origin. Each peer builds Relay 09 from the same layout.
UCLASS()
class SKYBREAK_API ASkyArena : public AActor
{
    GENERATED_BODY()

public:
    ASkyArena();

    static TArray<FTransform> GetStarts();
    static TArray<FVector> GetWaypoints();

protected:
    virtual void BeginPlay() override;

private:
    UPROPERTY()
    TObjectPtr<UStaticMesh> Cube;

    UPROPERTY()
    TObjectPtr<UStaticMesh> Cylinder;

    UPROPERTY()
    TObjectPtr<UStaticMesh> Sphere;

    UPROPERTY()
    TObjectPtr<UMaterialInterface> Paint;
};
