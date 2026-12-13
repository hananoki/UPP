#pragma once

#include "CoreMinimal.h"
#include "Misc/EnumRange.h"

#include "$(FileName).generated.h"

UENUM( BlueprintType )
enum class $(ClassName) : uint8 {
	Value01,
	Value02,
	Value03,
	Count	UMETA( Hidden )
};

ENUM_RANGE_BY_COUNT( $(ClassName), $(ClassName)::Count );
