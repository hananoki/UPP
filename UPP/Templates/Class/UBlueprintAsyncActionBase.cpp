#include "$(IncludeFile).h"

/////////////////////////////////////////
$(ClassName)::$(ClassName)( const FObjectInitializer& ObjectInitializer )
	:Super( ObjectInitializer ) {
}


/////////////////////////////////////////
$(ClassName)* $(ClassName)::$(FileName)( UObject* WorldContextObject ) {
	auto* Action = NewObject<$(ClassName)>();

	Action->RegisterWithGameInstance( WorldContextObject );
	return Action;
}


/// ノード実行時に呼ばれる関数
void $(ClassName)::Activate() {
	// SetReadyToDestroy();
}
