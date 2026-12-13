#pragma once
#include "Animation/AnimNotifies/AnimNotify.h"

#include "$(FileName).generated.h"


UCLASS()
class $(ApiName)_API $(ClassName) : public UAnimNotify {
	GENERATED_BODY()
public:
	virtual void Notify( USkeletalMeshComponent* MeshComp, UAnimSequenceBase* Animation, const FAnimNotifyEventReference& EventReference ) override;
};
