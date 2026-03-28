#include "BotBrain.h"

TArray<FWordData> UBotBrain::OptimizedDictionary;

static const TArray<TArray<FString>> KanaCycleGroups =
{
	{ TEXT("あ"), TEXT("ぁ") },
	{ TEXT("い"), TEXT("ぃ") },
	{ TEXT("う"), TEXT("ぅ"), TEXT("ゔ") },
	{ TEXT("え"), TEXT("ぇ") },
	{ TEXT("お"), TEXT("ぉ") },

	{ TEXT("か"), TEXT("が") },
	{ TEXT("き"), TEXT("ぎ") },
	{ TEXT("く"), TEXT("ぐ") },
	{ TEXT("け"), TEXT("げ") },
	{ TEXT("こ"), TEXT("ご") },

	{ TEXT("さ"), TEXT("ざ") },
	{ TEXT("し"), TEXT("じ") },
	{ TEXT("す"), TEXT("ず") },
	{ TEXT("せ"), TEXT("ぜ") },
	{ TEXT("そ"), TEXT("ぞ") },

	{ TEXT("た"), TEXT("だ") },
	{ TEXT("ち"), TEXT("ぢ") },
	{ TEXT("つ"), TEXT("づ"), TEXT("っ") },
	{ TEXT("て"), TEXT("で") },
	{ TEXT("と"), TEXT("ど") },

	{ TEXT("な") },
	{ TEXT("に") },
	{ TEXT("ぬ") },
	{ TEXT("ね") },
	{ TEXT("の") },

	{ TEXT("は"), TEXT("ば"), TEXT("ぱ") },
	{ TEXT("ひ"), TEXT("び"), TEXT("ぴ") },
	{ TEXT("ふ"), TEXT("ぶ"), TEXT("ぷ") },
	{ TEXT("へ"), TEXT("べ"), TEXT("ぺ") },
	{ TEXT("ほ"), TEXT("ぼ"), TEXT("ぽ") },

	{ TEXT("ま") },
	{ TEXT("み") },
	{ TEXT("む") },
	{ TEXT("め") },
	{ TEXT("も") },

	{ TEXT("や"), TEXT("ゃ") },
	{ TEXT("ゆ"), TEXT("ゅ") },
	{ TEXT("よ"), TEXT("ょ") },

	{ TEXT("ら") },
	{ TEXT("り") },
	{ TEXT("る") },
	{ TEXT("れ") },
	{ TEXT("ろ") },

	{ TEXT("わ"), TEXT("ゎ") },
	{ TEXT("を") },
	{ TEXT("ん") }
};

// 헤더 안 건드리기 위해 유지
static TArray<FString> GCurrentHandTiles;

// ------------------------------------------------------------
// 기본 유틸
// ------------------------------------------------------------
static FString GetKanaGroupKey(const FString& InLetter)
{
	for (const TArray<FString>& Group : KanaCycleGroups)
	{
		for (const FString& Letter : Group)
		{
			if (Letter.Equals(InLetter, ESearchCase::CaseSensitive))
			{
				return Group.Num() > 0 ? Group[0] : InLetter;
			}
		}
	}

	return InLetter;
}

static bool AreKanaCompatible(const FString& A, const FString& B)
{
	return GetKanaGroupKey(A).Equals(GetKanaGroupKey(B), ESearchCase::CaseSensitive);
}

static TArray<FString> SplitLettersExactInternal(const FString& Word)
{
	TArray<FString> Out;
	for (int32 i = 0; i < Word.Len(); ++i)
	{
		Out.Add(Word.Mid(i, 1));
	}
	return Out;
}

static void AppendWordLetters(const FString& Word, TArray<FString>& OutLetters)
{
	for (int32 i = 0; i < Word.Len(); ++i)
	{
		OutLetters.Add(Word.Mid(i, 1));
	}
}

static void AppendWordsLetters(const TArray<FString>& Words, TArray<FString>& OutLetters)
{
	for (const FString& Word : Words)
	{
		AppendWordLetters(Word, OutLetters);
	}
}

static bool ConsumeExactOrCompatible(TArray<FString>& Pool, const FString& TargetLetter)
{
	// 1순위: 정확히 같은 글자
	for (int32 i = 0; i < Pool.Num(); ++i)
	{
		if (Pool[i].Equals(TargetLetter, ESearchCase::CaseSensitive))
		{
			Pool.RemoveAt(i);
			return true;
		}
	}

	// 2순위: 같은 카나 그룹
	for (int32 i = 0; i < Pool.Num(); ++i)
	{
		if (AreKanaCompatible(Pool[i], TargetLetter))
		{
			Pool.RemoveAt(i);
			return true;
		}
	}

	return false;
}

static bool CanBuildWordFromPool(const FString& Word, const TArray<FString>& SourcePool)
{
	TArray<FString> TempPool = SourcePool;
	const TArray<FString> Letters = SplitLettersExactInternal(Word);

	for (const FString& Letter : Letters)
	{
		if (!ConsumeExactOrCompatible(TempPool, Letter))
		{
			return false;
		}
	}

	return true;
}

static bool WordContainsCompatibleLetter(const FString& Word, const FString& AnchorLetter)
{
	for (int32 i = 0; i < Word.Len(); ++i)
	{
		if (AreKanaCompatible(Word.Mid(i, 1), AnchorLetter))
		{
			return true;
		}
	}
	return false;
}

static FString MakeSortedPoolKey(const TArray<FString>& Pool)
{
	TArray<FString> Sorted = Pool;
	Sorted.Sort([](const FString& A, const FString& B)
	{
		return A < B;
	});

	FString Key;
	for (const FString& Letter : Sorted)
	{
		Key += Letter;
		Key += TEXT("|");
	}
	return Key;
}

// ------------------------------------------------------------
// 단어 1개를 BoardPool / HandPool 에서 소비하는 정확 백트래킹
// - exact 우선
// - board 우선
// - 성공 시 실제 풀을 갱신
// ------------------------------------------------------------
static bool TryConsumeWordRecursive(
	const TArray<FString>& Letters,
	int32 LetterIndex,
	TArray<FString>& BoardPool,
	TArray<FString>& HandPool,
	int32 CurrentHandUsed,
	int32 MaxAdditionalHandUse,
	int32& OutAdditionalHandUse,
	int32& OutUsedBoardCount
)
{
	if (CurrentHandUsed > MaxAdditionalHandUse)
	{
		return false;
	}

	if (LetterIndex >= Letters.Num())
	{
		OutAdditionalHandUse = CurrentHandUsed;
		return true;
	}

	const FString& Need = Letters[LetterIndex];

	struct FCandidate
	{
		bool bFromHand = false;
		int32 PoolIndex = INDEX_NONE;
		bool bExact = false;
	};

	TArray<FCandidate> Candidates;

	auto CollectCandidates = [&](const TArray<FString>& Pool, bool bFromHand)
	{
		// exact 먼저
		for (int32 i = 0; i < Pool.Num(); ++i)
		{
			if (Pool[i].Equals(Need, ESearchCase::CaseSensitive))
			{
				FCandidate C;
				C.bFromHand = bFromHand;
				C.PoolIndex = i;
				C.bExact = true;
				Candidates.Add(C);
			}
		}

		// compatible 그 다음
		for (int32 i = 0; i < Pool.Num(); ++i)
		{
			if (!Pool[i].Equals(Need, ESearchCase::CaseSensitive) &&
				AreKanaCompatible(Pool[i], Need))
			{
				FCandidate C;
				C.bFromHand = bFromHand;
				C.PoolIndex = i;
				C.bExact = false;
				Candidates.Add(C);
			}
		}
	};

	// board 우선, hand 후순위
	CollectCandidates(BoardPool, false);
	CollectCandidates(HandPool, true);

	for (const FCandidate& Candidate : Candidates)
	{
		FString SavedLetter;
		if (Candidate.bFromHand)
		{
			if (!HandPool.IsValidIndex(Candidate.PoolIndex))
			{
				continue;
			}

			SavedLetter = HandPool[Candidate.PoolIndex];
			HandPool.RemoveAt(Candidate.PoolIndex);

			if (TryConsumeWordRecursive(
				Letters,
				LetterIndex + 1,
				BoardPool,
				HandPool,
				CurrentHandUsed + 1,
				MaxAdditionalHandUse,
				OutAdditionalHandUse,
				OutUsedBoardCount))
			{
				return true;
			}

			HandPool.Insert(SavedLetter, Candidate.PoolIndex);
		}
		else
		{
			if (!BoardPool.IsValidIndex(Candidate.PoolIndex))
			{
				continue;
			}

			SavedLetter = BoardPool[Candidate.PoolIndex];
			BoardPool.RemoveAt(Candidate.PoolIndex);

			if (TryConsumeWordRecursive(
				Letters,
				LetterIndex + 1,
				BoardPool,
				HandPool,
				CurrentHandUsed,
				MaxAdditionalHandUse,
				OutAdditionalHandUse,
				OutUsedBoardCount))
			{
				OutUsedBoardCount++;
				return true;
			}

			BoardPool.Insert(SavedLetter, Candidate.PoolIndex);
		}
	}

	return false;
}

static bool TryConsumeWordFromPools(
	const FString& Word,
	TArray<FString>& InOutBoardPool,
	TArray<FString>& InOutHandPool,
	int32 MaxAdditionalHandUse,
	int32& OutAdditionalHandUse,
	int32& OutUsedBoardCount
)
{
	TArray<FString> TempBoard = InOutBoardPool;
	TArray<FString> TempHand = InOutHandPool;

	OutAdditionalHandUse = 0;
	OutUsedBoardCount = 0;

	const TArray<FString> Letters = SplitLettersExactInternal(Word);

	if (!TryConsumeWordRecursive(
		Letters,
		0,
		TempBoard,
		TempHand,
		0,
		MaxAdditionalHandUse,
		OutAdditionalHandUse,
		OutUsedBoardCount))
	{
		return false;
	}

	InOutBoardPool = MoveTemp(TempBoard);
	InOutHandPool = MoveTemp(TempHand);
	return true;
}

// ------------------------------------------------------------
// DFS 상태
// ------------------------------------------------------------
struct FLocalizedSearchContext
{
	const TArray<FWordData>* Dictionary = nullptr;
	int32 TargetHandUse = 1;
};

static bool SearchWordCombinationRecursive(
	const FLocalizedSearchContext& Context,
	TArray<FString>& BoardPool,
	TArray<FString>& HandPool,
	int32 UsedHandCount,
	TArray<FString>& CurrentWords,
	TArray<FString>& OutSolvedWords,
	TSet<FString>& VisitedStates
)
{
	// 보드에서 풀어온 글자를 모두 단어에 사용했고,
	// 손패도 정확히 목표만큼 썼으면 성공
	if (BoardPool.Num() == 0)
	{
		if (UsedHandCount == Context.TargetHandUse && CurrentWords.Num() > 0)
		{
			OutSolvedWords = CurrentWords;
			return true;
		}
		return false;
	}

	if (UsedHandCount > Context.TargetHandUse)
	{
		return false;
	}

	const int32 RemainingHandBudget = Context.TargetHandUse - UsedHandCount;
	const int32 MaxWordLen = BoardPool.Num() + RemainingHandBudget;
	if (MaxWordLen < 2)
	{
		return false;
	}

	const FString StateKey =
		MakeSortedPoolKey(BoardPool) +
		TEXT("##") +
		MakeSortedPoolKey(HandPool) +
		TEXT("##") +
		LexToString(UsedHandCount);

	if (VisitedStates.Contains(StateKey))
	{
		return false;
	}
	VisitedStates.Add(StateKey);

	// 앵커: 아직 처리되지 않은 보드 글자 하나
	const FString AnchorLetter = BoardPool[0];

	// 후보 단어를 길고 짧고가 아니라
	// "현재 앵커를 포함하며 / 전체 길이가 허용 범위 내" 인 것만 본다.
	for (const FWordData& Data : *Context.Dictionary)
	{
		const FString& CandidateWord = Data.Word;

		if (CandidateWord.Len() < 2 || CandidateWord.Len() > MaxWordLen)
		{
			continue;
		}

		if (!WordContainsCompatibleLetter(CandidateWord, AnchorLetter))
		{
			continue;
		}

		// 전체 풀에서 만들 수 있는지 먼저 빠르게 필터
		TArray<FString> TotalPool = BoardPool;
		TotalPool.Append(HandPool);
		if (!CanBuildWordFromPool(CandidateWord, TotalPool))
		{
			continue;
		}

		TArray<FString> NextBoardPool = BoardPool;
		TArray<FString> NextHandPool = HandPool;

		int32 AdditionalHandUsed = 0;
		int32 UsedBoardCount = 0;
		if (!TryConsumeWordFromPools(
			CandidateWord,
			NextBoardPool,
			NextHandPool,
			RemainingHandBudget,
			AdditionalHandUsed,
			UsedBoardCount))
		{
			continue;
		}

		// 최소 한 장의 보드 글자는 꼭 소모해야 함
		// 그래야 "열어둔 바닥 단어들"을 실제로 재구성하는 의미가 생김
		if (UsedBoardCount <= 0)
		{
			continue;
		}

		CurrentWords.Add(CandidateWord);

		if (SearchWordCombinationRecursive(
			Context,
			NextBoardPool,
			NextHandPool,
			UsedHandCount + AdditionalHandUsed,
			CurrentWords,
			OutSolvedWords,
			VisitedStates))
		{
			return true;
		}

		CurrentWords.Pop();
	}

	return false;
}

static bool FindRebuildForUnlockedWords(
	const TArray<FString>& UnlockedBoardWords,
	const TArray<FString>& HandTiles,
	const TArray<FWordData>& Dictionary,
	int32 TargetHandUse,
	TArray<FString>& OutRebuiltWords
)
{
	TArray<FString> BoardPool;
	TArray<FString> HandPool = HandTiles;

	AppendWordsLetters(UnlockedBoardWords, BoardPool);

	FLocalizedSearchContext Context;
	Context.Dictionary = &Dictionary;
	Context.TargetHandUse = TargetHandUse;

	TArray<FString> CurrentWords;
	TSet<FString> VisitedStates;

	return SearchWordCombinationRecursive(
		Context,
		BoardPool,
		HandPool,
		0,
		CurrentWords,
		OutRebuiltWords,
		VisitedStates
	);
}

// ------------------------------------------------------------
// 손패만으로 단어 추가 가능한지 검사
// - 정확히 TargetHandUse 장을 쓰는 단어
// - 기존 바닥 단어는 그대로 유지
// ------------------------------------------------------------
static bool FindHandOnlyAddWord(
	const TArray<FString>& HandTiles,
	const TArray<FString>& ExistingBoardWords,
	const TArray<FWordData>& Dictionary,
	int32 TargetHandUse,
	TArray<FString>& OutBoardWords
)
{
	for (const FWordData& Data : Dictionary)
	{
		const FString& Word = Data.Word;
		if (Word.Len() != TargetHandUse)
		{
			continue;
		}

		TArray<FString> TempHand = HandTiles;
		if (!CanBuildWordFromPool(Word, TempHand))
		{
			continue;
		}

		OutBoardWords = ExistingBoardWords;
		OutBoardWords.Add(Word);
		return true;
	}

	return false;
}

// ------------------------------------------------------------
// 조합 생성 도우미
// ------------------------------------------------------------
static void BuildIndexCombinationRecursive(
	int32 Start,
	int32 NeedCount,
	int32 MaxCount,
	TArray<int32>& Current,
	TArray<TArray<int32>>& OutAll
)
{
	if (Current.Num() == NeedCount)
	{
		OutAll.Add(Current);
		return;
	}

	for (int32 i = Start; i < MaxCount; ++i)
	{
		Current.Add(i);
		BuildIndexCombinationRecursive(i + 1, NeedCount, MaxCount, Current, OutAll);
		Current.Pop();
	}
}

static TArray<TArray<int32>> BuildIndexCombinations(int32 MaxCount, int32 PickCount)
{
	TArray<TArray<int32>> Out;
	TArray<int32> Current;
	BuildIndexCombinationRecursive(0, PickCount, MaxCount, Current, Out);
	return Out;
}

static bool IsIndexInArray(const TArray<int32>& Indices, int32 Value)
{
	for (int32 Index : Indices)
	{
		if (Index == Value)
		{
			return true;
		}
	}
	return false;
}

// ------------------------------------------------------------
// 사전 정렬: 이번 AI 규칙엔 "최적화"보다 "빨리 첫 해 찾기"가 중요
// - 짧은 단어 먼저
// - 같은 길이면 사전순
// ------------------------------------------------------------
static void SortDictionaryForFastPlayableSearch(TArray<FWordData>& InOutWords)
{
	InOutWords.Sort([](const FWordData& A, const FWordData& B)
	{
		if (A.Word.Len() != B.Word.Len())
		{
			return A.Word.Len() < B.Word.Len();
		}
		return A.Word < B.Word;
	});
}

// ------------------------------------------------------------
// UBotBrain
// ------------------------------------------------------------
void UBotBrain::LoadDictionaryToBrain(const TArray<FString>& Words)
{
	OptimizedDictionary.Empty();

	for (const FString& Word : Words)
	{
		// 1글자 단어 제외
		if (Word.Len() < 2)
		{
			continue;
		}

		FWordData NewWordData;
		NewWordData.Word = Word;

		for (int32 i = 0; i < Word.Len(); ++i)
		{
			const FString SingleLetter = Word.Mid(i, 1);
			NewWordData.LetterCounts.FindOrAdd(SingleLetter, 0)++;
		}

		OptimizedDictionary.Add(NewWordData);
	}

	SortDictionaryForFastPlayableSearch(OptimizedDictionary);

	UE_LOG(LogTemp, Warning, TEXT("AI 두뇌 로드 완료: %d words"), OptimizedDictionary.Num());
}

bool UBotBrain::IsWordInDictionary(const FString& WordToCheck)
{
	for (const FWordData& Data : OptimizedDictionary)
	{
		if (Data.Word == WordToCheck)
		{
			return true;
		}
	}

	return false;
}

TArray<FString> UBotBrain::CalculateBestMove(const TArray<FString>& HandTiles, const TArray<FString>& BoardWords)
{
	UE_LOG(LogTemp, Warning, TEXT("=== AI 계산 시작 ==="));
	UE_LOG(LogTemp, Warning, TEXT("HandTiles Num: %d"), HandTiles.Num());
	for (const FString& Tile : HandTiles)
	{
		UE_LOG(LogTemp, Warning, TEXT("  HandTile: %s"), *Tile);
	}

	UE_LOG(LogTemp, Warning, TEXT("BoardWords Num: %d"), BoardWords.Num());
	for (const FString& Word : BoardWords)
	{
		UE_LOG(LogTemp, Warning, TEXT("  BoardWord: %s"), *Word);
	}

	GCurrentHandTiles = HandTiles;

	if (OptimizedDictionary.Num() == 0)
	{
		UE_LOG(LogTemp, Warning, TEXT("사전이 비어 있음"));
		return TArray<FString>();
	}

	// ------------------------------------------------------------
	// 1) 손패만으로 새 단어 추가 가능한지 먼저 검사
	//    - 기존 바닥 단어는 그대로 유지
	//    - 1장 -> 2장 -> 3장 순서
	// ------------------------------------------------------------
	for (int32 TargetHandUse = 1; TargetHandUse <= 3; ++TargetHandUse)
	{
		TArray<FString> HandOnlyResult;
		if (FindHandOnlyAddWord(
			HandTiles,
			BoardWords,
			OptimizedDictionary,
			TargetHandUse,
			HandOnlyResult))
		{
			UE_LOG(LogTemp, Warning, TEXT("손패 단독 플레이 성공: HandUse=%d"), TargetHandUse);
			for (const FString& Word : HandOnlyResult)
			{
				UE_LOG(LogTemp, Warning, TEXT("  Result Word: %s"), *Word);
			}
			return HandOnlyResult;
		}
	}

	// ------------------------------------------------------------
	// 2) 손패 단독이 안 되면 바닥 일부만 풀어서 재구성
	//    - 바닥 단어 1개 -> 2개 -> 3개만 우선 시도
	//    - 바닥이 아주 적을 때만 4개까지 허용
	// ------------------------------------------------------------
	const int32 BoardWordCount = BoardWords.Num();
	int32 MaxMutableGroups = 3;
	if (BoardWordCount <= 6)
	{
		MaxMutableGroups = 4;
	}
	MaxMutableGroups = FMath::Min(MaxMutableGroups, BoardWordCount);

	for (int32 TargetHandUse = 1; TargetHandUse <= 3; ++TargetHandUse)
	{
		for (int32 MutableGroupCount = 1; MutableGroupCount <= MaxMutableGroups; ++MutableGroupCount)
		{
			const TArray<TArray<int32>> Combinations = BuildIndexCombinations(BoardWordCount, MutableGroupCount);

			for (const TArray<int32>& PickedIndices : Combinations)
			{
				TArray<FString> LockedWords;
				TArray<FString> UnlockedWords;

				for (int32 i = 0; i < BoardWords.Num(); ++i)
				{
					if (IsIndexInArray(PickedIndices, i))
					{
						UnlockedWords.Add(BoardWords[i]);
					}
					else
					{
						LockedWords.Add(BoardWords[i]);
					}
				}

				TArray<FString> RebuiltWords;
				if (FindRebuildForUnlockedWords(
					UnlockedWords,
					HandTiles,
					OptimizedDictionary,
					TargetHandUse,
					RebuiltWords))
				{
					TArray<FString> FinalBoard = LockedWords;
					FinalBoard.Append(RebuiltWords);

					UE_LOG(LogTemp, Warning,
						TEXT("부분 재배치 성공: HandUse=%d / MutableGroups=%d"),
						TargetHandUse,
						MutableGroupCount);

					for (const FString& Word : FinalBoard)
					{
						UE_LOG(LogTemp, Warning, TEXT("  Final Word: %s"), *Word);
					}

					return FinalBoard;
				}
			}
		}
	}

	UE_LOG(LogTemp, Warning, TEXT("AI 턴 넘김: 가능한 수를 찾지 못함"));
	return TArray<FString>();
}

TArray<FTileMoveResult> UBotBrain::GenerateTileMoveResults(
	const TArray<FTileState>& CurrentTiles,
	const TArray<FString>& NewWords,
	bool bEnableLog
)
{
	TArray<FTileMoveResult> Results;

	const int32 BoardRows = 5;
	const int32 BoardCols = 20;

	struct FSlot
	{
		FString Letter;
		FString Group;
		int32 Row = -1;
		int32 Col = -1;
		bool bFilled = false;
	};

	auto SplitLettersExact = [](const FString& Word) -> TArray<FString>
	{
		TArray<FString> Out;
		for (int32 i = 0; i < Word.Len(); ++i)
		{
			Out.Add(Word.Mid(i, 1));
		}
		return Out;
	};

	TArray<FSlot> Slots;

	// ------------------------------------------------------------
	// 1) NewWords 멀티셋 카운트
	// ------------------------------------------------------------
	TMap<FString, int32> RemainingWordCounts;
	for (const FString& Word : NewWords)
	{
		RemainingWordCounts.FindOrAdd(Word)++;
	}

	// ------------------------------------------------------------
	// 2) CurrentTiles 를 MyGroup 기준으로 묶기
	// ------------------------------------------------------------
	TMap<FString, TArray<int32>> CurrentGroupMap;
	for (int32 i = 0; i < CurrentTiles.Num(); ++i)
	{
		CurrentGroupMap.FindOrAdd(CurrentTiles[i].MyGroup).Add(i);
	}

	// ------------------------------------------------------------
	// 3) 현재 타일 사용 여부
	// ------------------------------------------------------------
	TArray<bool> TileUsed;
	TileUsed.Init(false, CurrentTiles.Num());

	// ------------------------------------------------------------
	// 4) 현재 보드 점유 / 최종 예약 점유
	// ------------------------------------------------------------
	bool CurrentOccupied[5][20];
	bool ReservedOccupied[5][20];

	for (int32 r = 0; r < BoardRows; ++r)
	{
		for (int32 c = 0; c < BoardCols; ++c)
		{
			CurrentOccupied[r][c] = false;
			ReservedOccupied[r][c] = false;
		}
	}

	for (const FTileState& Tile : CurrentTiles)
	{
		if (Tile.RowIndex >= 0 && Tile.RowIndex < BoardRows &&
			Tile.ColIndex >= 0 && Tile.ColIndex < BoardCols)
		{
			CurrentOccupied[Tile.RowIndex][Tile.ColIndex] = true;
		}
	}

	// ------------------------------------------------------------
	// 5) MyGroup 이 NewWords 에 있으면 그 그룹 전체 Stay
	// ------------------------------------------------------------
	for (auto& Pair : CurrentGroupMap)
	{
		const FString& GroupName = Pair.Key;
		TArray<int32>& TileIndices = Pair.Value;

		int32* FoundCount = RemainingWordCounts.Find(GroupName);
		if (FoundCount && *FoundCount > 0)
		{
			for (int32 TileIndex : TileIndices)
			{
				const FTileState& Tile = CurrentTiles[TileIndex];

				FTileMoveResult Result;
				Result.CommandType = ETileCommandType::Stay;
				Result.TileKey = Tile.TileKey;
				Result.Letter = Tile.Letter;
				Result.OldGroup = Tile.MyGroup;
				Result.NewGroup = Tile.MyGroup;
				Result.FromRow = Tile.RowIndex;
				Result.FromCol = Tile.ColIndex;
				Result.ToRow = Tile.RowIndex;
				Result.ToCol = Tile.ColIndex;

				Results.Add(Result);
				TileUsed[TileIndex] = true;

				if (Tile.RowIndex >= 0 && Tile.RowIndex < BoardRows &&
					Tile.ColIndex >= 0 && Tile.ColIndex < BoardCols)
				{
					ReservedOccupied[Tile.RowIndex][Tile.ColIndex] = true;
				}
			}

			(*FoundCount)--;
		}
	}

	// ------------------------------------------------------------
	// 6) 실제로 새로 배치해야 하는 단어 목록 구성
	// ------------------------------------------------------------
	TMap<FString, int32> PlaceWordCounts = RemainingWordCounts;
	TArray<FString> WordsToPlace;

	for (const FString& Word : NewWords)
	{
		int32* CountPtr = PlaceWordCounts.Find(Word);
		if (CountPtr && *CountPtr > 0)
		{
			WordsToPlace.Add(Word);
			(*CountPtr)--;
		}
	}

	// 짧은 단어 먼저 배치: 지금 AI 규칙과 더 잘 맞음
	WordsToPlace.Sort([](const FString& A, const FString& B)
	{
		if (A.Len() != B.Len())
		{
			return A.Len() < B.Len();
		}
		return A < B;
	});

	// ------------------------------------------------------------
	// 7) 단어 배치 가능 여부 검사
	// ------------------------------------------------------------
	auto CanPlaceWordAt = [&](const FString& Word, int32 StartRow, int32 StartCol) -> bool
	{
		if (StartRow < 0 || StartRow >= BoardRows)
		{
			return false;
		}

		const int32 WordLen = Word.Len();
		const int32 EndCol = StartCol + WordLen - 1;

		if (StartCol < 0 || EndCol >= BoardCols)
		{
			return false;
		}

		for (int32 i = 0; i < WordLen; ++i)
		{
			const int32 Col = StartCol + i;

			if (CurrentOccupied[StartRow][Col])
			{
				return false;
			}

			if (ReservedOccupied[StartRow][Col])
			{
				return false;
			}
		}

		if (StartCol - 1 >= 0)
		{
			if (CurrentOccupied[StartRow][StartCol - 1] || ReservedOccupied[StartRow][StartCol - 1])
			{
				return false;
			}
		}

		if (EndCol + 1 < BoardCols)
		{
			if (CurrentOccupied[StartRow][EndCol + 1] || ReservedOccupied[StartRow][EndCol + 1])
			{
				return false;
			}
		}

		return true;
	};

	// ------------------------------------------------------------
	// 8) 단어를 슬롯으로 등록
	// ------------------------------------------------------------
	auto PlaceWordToSlots = [&](const FString& Word, int32 StartRow, int32 StartCol)
	{
		const TArray<FString> Letters = SplitLettersExact(Word);

		for (int32 i = 0; i < Letters.Num(); ++i)
		{
			FSlot Slot;
			Slot.Letter = Letters[i];
			Slot.Group = Word;
			Slot.Row = StartRow;
			Slot.Col = StartCol + i;
			Slot.bFilled = false;
			Slots.Add(Slot);

			ReservedOccupied[StartRow][StartCol + i] = true;
		}
	};

	// ------------------------------------------------------------
	// 9) WordsToPlace 를 현재 빈칸에만 배치
	// ------------------------------------------------------------
	for (const FString& Word : WordsToPlace)
	{
		bool bPlaced = false;

		for (int32 Row = 0; Row < BoardRows && !bPlaced; ++Row)
		{
			for (int32 Col = 0; Col < BoardCols && !bPlaced; ++Col)
			{
				if (CanPlaceWordAt(Word, Row, Col))
				{
					PlaceWordToSlots(Word, Row, Col);
					bPlaced = true;
				}
			}
		}

		if (!bPlaced)
		{
			UE_LOG(LogTemp, Warning,
				TEXT("GenerateTileMoveResults: 단어 [%s] 를 현재 보드 빈칸에 배치할 수 없습니다."),
				*Word);
		}
	}

	// ------------------------------------------------------------
	// 10) 남은 현재 타일 -> 슬롯으로 Move
	// ------------------------------------------------------------
	for (int32 i = 0; i < CurrentTiles.Num(); ++i)
	{
		if (TileUsed[i])
		{
			continue;
		}

		const FTileState& Tile = CurrentTiles[i];

		int32 BestSlotIndex = INDEX_NONE;
		int32 BestDist = MAX_int32;
		bool bBestWasExactMatch = false;

		for (int32 s = 0; s < Slots.Num(); ++s)
		{
			if (Slots[s].bFilled)
			{
				continue;
			}

			if (!AreKanaCompatible(Slots[s].Letter, Tile.Letter))
			{
				continue;
			}

			const bool bExactMatch = Slots[s].Letter.Equals(Tile.Letter, ESearchCase::CaseSensitive);

			const int32 Dist =
				FMath::Abs(Tile.RowIndex - Slots[s].Row) +
				FMath::Abs(Tile.ColIndex - Slots[s].Col);

			if (BestSlotIndex == INDEX_NONE)
			{
				BestSlotIndex = s;
				BestDist = Dist;
				bBestWasExactMatch = bExactMatch;
			}
			else
			{
				if ((bExactMatch && !bBestWasExactMatch) ||
					(bExactMatch == bBestWasExactMatch && Dist < BestDist))
				{
					BestSlotIndex = s;
					BestDist = Dist;
					bBestWasExactMatch = bExactMatch;
				}
			}
		}

		if (BestSlotIndex != INDEX_NONE)
		{
			FSlot& Slot = Slots[BestSlotIndex];

			FTileMoveResult Result;
			Result.CommandType = ETileCommandType::Move;
			Result.TileKey = Tile.TileKey;
			Result.Letter = Slot.Letter;
			Result.OldGroup = Tile.MyGroup;
			Result.NewGroup = Slot.Group;
			Result.FromRow = Tile.RowIndex;
			Result.FromCol = Tile.ColIndex;
			Result.ToRow = Slot.Row;
			Result.ToCol = Slot.Col;

			Results.Add(Result);

			Slot.bFilled = true;
			TileUsed[i] = true;
		}
	}

	// ------------------------------------------------------------
	// 11) 남은 슬롯 -> Spawn
	// ------------------------------------------------------------
	for (const FSlot& Slot : Slots)
	{
		if (Slot.bFilled)
		{
			continue;
		}

		FTileMoveResult Result;
		Result.CommandType = ETileCommandType::Spawn;
		Result.TileKey = -1;
		Result.Letter = Slot.Letter;
		Result.OldGroup = TEXT("");
		Result.NewGroup = Slot.Group;
		Result.FromRow = -1;
		Result.FromCol = -1;
		Result.ToRow = Slot.Row;
		Result.ToCol = Slot.Col;

		Results.Add(Result);
	}

	// ------------------------------------------------------------
	// 11.5) 애니메이션용 반환 순서 정렬
	// ------------------------------------------------------------
	struct FResultGroup
	{
		FString GroupName;
		TArray<FTileMoveResult> Items;
		int32 AnimatedCount = 0;
		int32 TopRow = MAX_int32;
		int32 LeftCol = MAX_int32;
	};

	TArray<FResultGroup> OrderedGroups;
	TMap<FString, int32> GroupIndexMap;

	for (const FTileMoveResult& Result : Results)
	{
		const FString GroupKey = Result.NewGroup;

		int32 GroupIndex = INDEX_NONE;
		if (int32* FoundIndex = GroupIndexMap.Find(GroupKey))
		{
			GroupIndex = *FoundIndex;
		}
		else
		{
			FResultGroup NewGroup;
			NewGroup.GroupName = GroupKey;
			GroupIndex = OrderedGroups.Add(NewGroup);
			GroupIndexMap.Add(GroupKey, GroupIndex);
		}

		FResultGroup& Group = OrderedGroups[GroupIndex];
		Group.Items.Add(Result);

		if (Result.CommandType != ETileCommandType::Stay)
		{
			Group.AnimatedCount++;
		}

		Group.TopRow = FMath::Min(Group.TopRow, Result.ToRow);
		Group.LeftCol = FMath::Min(Group.LeftCol, Result.ToCol);
	}

	for (FResultGroup& Group : OrderedGroups)
	{
		Group.Items.Sort([](const FTileMoveResult& A, const FTileMoveResult& B)
		{
			if (A.ToRow != B.ToRow)
			{
				return A.ToRow < B.ToRow;
			}

			if (A.ToCol != B.ToCol)
			{
				return A.ToCol < B.ToCol;
			}

			const int32 PriorityA =
				(A.CommandType == ETileCommandType::Move)  ? 0 :
				(A.CommandType == ETileCommandType::Spawn) ? 1 : 2;

			const int32 PriorityB =
				(B.CommandType == ETileCommandType::Move)  ? 0 :
				(B.CommandType == ETileCommandType::Spawn) ? 1 : 2;

			if (PriorityA != PriorityB)
			{
				return PriorityA < PriorityB;
			}

			return A.TileKey < B.TileKey;
		});
	}

	OrderedGroups.Sort([](const FResultGroup& A, const FResultGroup& B)
	{
		if (A.AnimatedCount != B.AnimatedCount)
		{
			return A.AnimatedCount < B.AnimatedCount;
		}

		if (A.TopRow != B.TopRow)
		{
			return A.TopRow < B.TopRow;
		}

		if (A.LeftCol != B.LeftCol)
		{
			return A.LeftCol < B.LeftCol;
		}

		return A.GroupName < B.GroupName;
	});

	TArray<FTileMoveResult> ReorderedResults;
	for (const FResultGroup& Group : OrderedGroups)
	{
		for (const FTileMoveResult& Item : Group.Items)
		{
			ReorderedResults.Add(Item);
		}
	}

	Results = MoveTemp(ReorderedResults);

	// ------------------------------------------------------------
	// 12) 로그
	// ------------------------------------------------------------
	if (bEnableLog)
	{
		UE_LOG(LogTemp, Warning, TEXT("=== TileMoveResults ==="));

		for (const FTileMoveResult& Result : Results)
		{
			const TCHAR* TypeStr = TEXT("Unknown");
			switch (Result.CommandType)
			{
			case ETileCommandType::Stay:  TypeStr = TEXT("Stay");  break;
			case ETileCommandType::Move:  TypeStr = TEXT("Move");  break;
			case ETileCommandType::Spawn: TypeStr = TEXT("Spawn"); break;
			}

			UE_LOG(LogTemp, Warning,
				TEXT("[%s] Letter=%s | Key=%d | From=(Row:%d, Col:%d) -> To=(Row:%d, Col:%d) | OldGroup=%s | NewGroup=%s"),
				TypeStr,
				*Result.Letter,
				Result.TileKey,
				Result.FromRow,
				Result.FromCol,
				Result.ToRow,
				Result.ToCol,
				*Result.OldGroup,
				*Result.NewGroup
			);
		}
	}

	return Results;
}

// ------------------------------------------------------------
// 헤더 호환용 유지
// 기존 전역 DFS 구조는 더 이상 실사용하지 않음
// ------------------------------------------------------------
void UBotBrain::SolveDFS(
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
)
{
	// 새 알고리즘에서는 사용하지 않음.
	// 헤더/블루프린트 호환을 위해 빈 구현만 유지.
}

FString UBotBrain::GetNextKanaVariant(const FString& InLetter)
{
	for (const TArray<FString>& Group : KanaCycleGroups)
	{
		for (int32 i = 0; i < Group.Num(); ++i)
		{
			if (Group[i].Equals(InLetter, ESearchCase::CaseSensitive))
			{
				return Group[(i + 1) % Group.Num()];
			}
		}
	}

	return InLetter;
}

FString UBotBrain::GetKanaBaseLetter(const FString& InLetter)
{
	for (const TArray<FString>& Group : KanaCycleGroups)
	{
		for (const FString& Letter : Group)
		{
			if (Letter.Equals(InLetter, ESearchCase::CaseSensitive))
			{
				return Group.Num() > 0 ? Group[0] : InLetter;
			}
		}
	}

	return InLetter;
}
