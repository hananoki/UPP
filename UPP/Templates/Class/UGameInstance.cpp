#include "$(IncludeFile).h"

/////////////////////////////////////////
void $(ClassName)::Init() {
	Super::Init();
	
}


/////////////////////////////////////////
$(ClassName)* $(ClassName)::GetInstance() {
	$(ClassName)* instance = nullptr;

	if( GEngine ) {
		auto* context = GEngine->GetWorldContextFromGameViewport( GEngine->GameViewport );
		instance = Cast<$(ClassName)>( context->OwningGameInstance );
	}

	return instance;
}
