using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KCViewer.Data;
using KCViewer.Fork.QuestTrackers;

namespace KCViewer.Fork.KcvViews;

/// <summary>
/// Fork: 진척 상황 수정 (mockup 20261214-quest-progress-edit-v2, approved "진척시안 승인"): one quest's tasks with
/// −, ＋ and a number from 0 to the task's count; 확인 saves, 취소 and ✕ drop the changes, 초기화 sets every number to 0
/// (saved with 확인). The fleet condition line is the quest panel's, read only.
/// </summary>
public sealed partial class KcvQuestProgressViewModel : ObservableObject
{
	private QuestTracker Tracker { get; }

	/// <summary>The menu's own words, without its access key: 진척 상황 수정.</summary>
	public string Title { get; } = Regex.Replace(QuestResources.ModifyProgress, @"\(_.\)|_", "").Trim();

	public string Header { get; }
	public string Status { get; }
	public string ConditionText { get; }
	public List<KcvQuestProgressTask> Tasks { get; }

	public string TaskHead => ForkStrings.QuestProgressTask;
	public string ValueHead => ForkStrings.QuestProgressValue;
	public string AdjustHead => ForkStrings.QuestProgressAdjust;
	public string ConditionHead => ForkStrings.QuestProgressCondition;
	public string ResetText => ForkStrings.QuestProgressReset;
	public string OkText => ForkStrings.QuestProgressOk;
	public string CancelText => ForkStrings.QuestProgressCancel;

	public KcvQuestProgressViewModel(QuestTracker tracker, QuestData? quest)
	{
		Tracker = tracker;

		Header = quest is null
			? $"ID: {tracker.QuestId}"
			: $"{quest.Code} {quest.Name} (ID: {tracker.QuestId})".TrimStart();
		Status = string.Join(" · ",
			quest?.State is 3 ? ForkStrings.QuestProgressComplete : ForkStrings.QuestProgressInProgress,
			ForkStrings.QuestProgressGame(quest?.Progress ?? 0));

		string condition = tracker.ConditionDisplay;
		ConditionText = string.IsNullOrEmpty(condition) ? ForkStrings.QuestProgressNone : condition;

		Tasks = tracker.Tasks
			.Select(t => new KcvQuestProgressTask(QuestTrackerText.ClearCondition(t, tracker.Definition.Conditions), t?.Count ?? 0, t?.Progress ?? 0, t is not (null or UnknownTask)))
			.ToList();
	}

	/// <summary>Every number to 0; saved with 확인.</summary>
	public void ResetAll()
	{
		foreach (KcvQuestProgressTask task in Tasks)
		{
			if (task.IsKnown) task.Value = 0;
		}
	}

	/// <summary>확인: the numbers become the tasks' progress.</summary>
	public void Apply()
	{
		Tracker.SetProgress(Tasks.Select(t => t.Value));
		KCDatabase.Instance.Quest.OnQuestUpdated();
	}
}

/// <summary>A task's row: its clear condition, its number and count; gold when the number reaches the count.</summary>
public sealed partial class KcvQuestProgressTask : ObservableObject
{
	public string Text { get; }
	public int Count { get; }

	/// <summary>A task type the viewer does not know cannot be changed.</summary>
	public bool IsKnown { get; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ProgressText), nameof(IsDone))]
	private int value;

	public string ProgressText => $"{Value} / {Count}";
	public bool IsDone => IsKnown && Value >= Count;

	public KcvQuestProgressTask(string text, int count, int progress, bool known)
	{
		Text = text;
		Count = Math.Max(count, 0);
		IsKnown = known;
		value = Math.Clamp(progress, 0, Count);
	}

	partial void OnValueChanged(int value)
	{
		int clamped = Math.Clamp(value, 0, Count);
		if (clamped != value) Value = clamped;
	}

	[RelayCommand]
	private void Increase() => Value++;

	[RelayCommand]
	private void Decrease() => Value--;
}
