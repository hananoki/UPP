#pragma once

#include "CoreMinimal.h"
#include "Engine/GameInstance.h"


#include "$(FileName).generated.h"


UCLASS()
class $(ApiName)_API $(ClassName) : public UGameInstance {
	GENERATED_BODY()
public:
	typedef $(ClassName) self_t;
	
	virtual void Init() override;
	
	UFUNCTION( BlueprintPure, DisplayName = "ゲームインスタンス" )
		static $(ClassName)* GetInstance();
};
