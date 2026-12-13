#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Character.h"
#include "$(FileName).generated.h"

UCLASS()
class $(ApiName)_API $(ClassName) : public ACharacter
{
	GENERATED_BODY()

public:
	// Sets default values for this character's properties
	$(ClassName)();

protected:
	// Called when the game starts or when spawned
	virtual void BeginPlay() override;

public:	
	// Called every frame
	virtual void Tick(float DeltaTime) override;

	// Called to bind functionality to input
	virtual void SetupPlayerInputComponent(class UInputComponent* PlayerInputComponent) override;

};
