namespace KCViewer.Fork;

public static partial class ForkStrings
{
	// the quest trackers (Fork/QuestTrackers): the fleet condition line's words (mockups 20261214-quest-tracker-conditions-v3
	// and 20261214-quest-tracker-hardcoded-v4, approved)
	public static string QuestTrackerRemodelAtLeast => T("이상", "以上", "or later");
	public static string QuestTrackerRemodelExact => T("한정", "限定", "only");
	public static string QuestTrackerNot => T("아님", "以外", "not");
	public static string QuestTrackerFleetSize => T("함선 수", "隻数", "ships");
	public static string QuestTrackerSlot(int slot) => T($"{slot}번 슬롯", $"スロット{slot}", $"slot {slot}");
	public static string QuestTrackerSortieFleet(int fleet) => T($"제{fleet}함대", $"第{fleet}艦隊", $"fleet {fleet}");

	// the data and the progress (log)
	public static string QuestTrackersFetched(int version) => T(
		$"임무 추적 자료를 받았습니다(버전 {version}).",
		$"任務トラッカーのデータを取得しました(バージョン {version})。",
		$"Fetched the quest tracker data (version {version}).");

	public static string QuestTrackersFetchFailed(string reason) => T(
		$"임무 추적 자료를 받지 못했습니다: {reason}",
		$"任務トラッカーのデータを取得できませんでした: {reason}",
		$"Could not fetch the quest tracker data: {reason}");

	public static string QuestTrackersReadFailed(string reason) => T(
		$"임무 추적 자료를 읽지 못했습니다: {reason}",
		$"任務トラッカーのデータを読み込めませんでした: {reason}",
		$"Could not read the quest tracker data: {reason}");

	public static string QuestTrackerUserReadFailed(string reason) => T(
		$"사용자 임무 추적(Record\\QuestTrackers.json)을 읽지 못했습니다: {reason}",
		$"ユーザーの任務トラッカー(Record\\QuestTrackers.json)を読み込めませんでした: {reason}",
		$"Could not read the user's quest trackers (Record\\QuestTrackers.json): {reason}");

	public static string QuestTrackerProgressTakenOver(int count) => T(
		$"이전 임무 추적 진척 {count}개를 옮겼습니다.",
		$"以前の任務トラッカーの進捗 {count} 件を引き継ぎました。",
		$"Took over the progress of {count} quest trackers.");

	public static string QuestTrackerProgressReadFailed(string reason) => T(
		$"임무 추적 진척을 읽지 못했습니다: {reason}",
		$"任務トラッカーの進捗を読み込めませんでした: {reason}",
		$"Could not read the quest tracker progress: {reason}");

	public static string QuestTrackerProgressSaveFailed(string reason) => T(
		$"임무 추적 진척을 저장하지 못했습니다: {reason}",
		$"任務トラッカーの進捗を保存できませんでした: {reason}",
		$"Could not save the quest tracker progress: {reason}");

	// 진척 상황 수정 (mockup 20261214-quest-progress-edit-v2, approved "진척시안 승인"); its title is the menu's
	public static string QuestProgressTask => T("과제", "任務", "Task");
	public static string QuestProgressValue => T("진척", "進捗", "Progress");
	public static string QuestProgressAdjust => T("조정", "調整", "Adjust");
	public static string QuestProgressCondition => T("편성 조건", "編成条件", "Fleet");
	public static string QuestProgressNone => T("없음", "なし", "None");
	public static string QuestProgressReset => T("초기화", "初期化", "Reset");
	public static string QuestProgressOk => T("확인", "OK", "OK");
	public static string QuestProgressCancel => T("취소", "キャンセル", "Cancel");
	public static string QuestProgressInProgress => T("진행 중", "遂行中", "In progress");
	public static string QuestProgressComplete => T("달성", "達成", "Complete");

	/// <summary>The game's own progress mark: 0 none, 1 50%, 2 80%.</summary>
	public static string QuestProgressGame(int mark) => mark switch
	{
		1 => T("게임 표시: 50% 이상", "ゲーム表示: 50%以上", "Game: 50% or more"),
		2 => T("게임 표시: 80% 이상", "ゲーム表示: 80%以上", "Game: 80% or more"),
		_ => T("게임 표시: 없음", "ゲーム表示: なし", "Game: none"),
	};
}
