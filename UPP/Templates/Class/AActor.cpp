#include "$(IncludeFile).h"

// Sets default values
$(ClassName)::$(ClassName)()
{
 	// Set this actor to call Tick() every frame.  You can turn this off to improve performance if you don't need it.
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
