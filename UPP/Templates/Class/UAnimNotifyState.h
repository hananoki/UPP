#pragma once
#include "Animation/AnimNotifies/AnimNotifyState.h"

#include "$(FileName).generated.h"


UCLASS()
class $(ApiName)_API $(ClassName) : public UAnimNotifyState {
	GENERATED_BODY()
public:
	virtual void NotifyBegin( USkeletalMeshComponent* MeshComp, UAnimSequenceBase* Animation, float TotalDuration, const FAnimNotifyEventReference& EventReference ) override;
	virtual void NotifyEnd( USkeletalMeshComponent* MeshComp, UAnimSequenceBase* Animation, const FAnimNotifyEventReference& EventReference ) override;
	virtual void NotifyTick( USkeletalMeshComponent* MeshComp, UAnimSequenceBase* Animation, float FrameDeltaTime, const FAnimNotifyEventReference& EventReference ) override;
};
