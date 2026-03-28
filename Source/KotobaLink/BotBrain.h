#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "BotBrain.generated.h"

USTRUCT(BlueprintType)
struct FWordData
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadWrite)
	FString Word;

	UPROPERTY()
	TMap<FString, int32> LetterCounts;
};

USTRUCT(BlueprintType)
struct FTileState
{
	GENERATED_BODY()

	// 현재 타일을 찾기 위한 키
	UPROPERTY(BlueprintReadWrite)
	int32 TileKey = -1;

	UPROPERTY(BlueprintReadWrite)
	FString Letter;

	// 현재 타일이 속한 단어 문자열
	UPROPERTY(BlueprintReadWrite)
	FString MyGroup;

	// 세로 인덱스 = 몇 번째 단어(행)
	UPROPERTY(BlueprintReadWrite)
	int32 RowIndex = -1;

	// 가로 인덱스 = 단어 안 몇 번째 글자(열)
	UPROPERTY(BlueprintReadWrite)
	int32 ColIndex = -1;
};

UENUM(BlueprintType)
enum class ETileCommandType : uint8
{
	Stay,
	Move,
	Spawn
};

USTRUCT(BlueprintType)
struct FTileMoveResult
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadWrite)
	ETileCommandType CommandType = ETileCommandType::Spawn;

	// 기존 타일이면 유효, Spawn이면 -1
	UPROPERTY(BlueprintReadWrite)
	int32 TileKey = -1;

	UPROPERTY(BlueprintReadWrite)
	FString Letter;

	UPROPERTY(BlueprintReadWrite)
	FString OldGroup;

	UPROPERTY(BlueprintReadWrite)
	FString NewGroup;

	UPROPERTY(BlueprintReadWrite)
	int32 FromRow = -1;

	UPROPERTY(BlueprintReadWrite)
	int32 FromCol = -1;

	UPROPERTY(BlueprintReadWrite)
	int32 ToRow = -1;

	UPROPERTY(BlueprintReadWrite)
	int32 ToCol = -1;
};

UCLASS()
class KOTOBALINK_API UBotBrain : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	static TArray<FWordData> OptimizedDictionary;

	UFUNCTION(BlueprintCallable, Category = "BotBrain")
	static void LoadDictionaryToBrain(const TArray<FString>& Words);

	UFUNCTION(BlueprintCallable, Category = "BotBrain")
	static bool IsWordInDictionary(const FString& WordToCheck);

	UFUNCTION(BlueprintCallable, Category = "BotBrain")
	static TArray<FString> CalculateBestMove(const TArray<FString>& HandTiles, const TArray<FString>& BoardWords);

	UFUNCTION(BlueprintCallable, Category = "BotBrain")
	static TArray<FTileMoveResult> GenerateTileMoveResults(
		const TArray<FTileState>& CurrentTiles,
		const TArray<FString>& NewWords,
		bool bEnableLog = true
	);

	static void SolveDFS(
		int32 StartIndex,
		TMap<FString, int32>& RemainingLetters,
		TArray<FString>& CurrentBoard,
		TArray<FString>& BestBoard,
		int32& BestCost,
		int32& BestHandUsed,
		const TArray<FWordData>& PossibleWords,
		const TMap<FString, int32>& OriginalBoardLetters,
		const TArray<FString>& OriginalBoardWords,
		int32& LoopCounter
	);
	
	UFUNCTION(BlueprintCallable)
	static FString GetNextKanaVariant(const FString& InLetter);
	
	UFUNCTION(BlueprintCallable)
	static FString GetKanaBaseLetter(const FString& InLetter);
};