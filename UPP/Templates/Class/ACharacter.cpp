#include "$(IncludeFile).h"

// Sets default values
$(ClassName)::$(ClassName)()
{
 	// Set this character to call Tick() every frame.  You can turn this off to improve performance if you don't need it.
	PrimaryActorTick.bCanEverTick = true;

}

// Called when the game starts or when spawned
void $(ClassName)::BeginPlay()
{
	Super::BeginPlay();
	
}

// Called every frame
void $(ClassName)::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);

}

// Called to bind functionality to input
void $(ClassName)::SetupPlayerInputComponent(UInputComponent* PlayerInputComponent)
{
	Super::SetupPlayerInputComponent(PlayerInputComponent);

}
