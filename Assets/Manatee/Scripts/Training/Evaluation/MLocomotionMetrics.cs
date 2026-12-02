using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// Per-episode metrics recorder of the locomotion agent. Keeps a short history for the Inspector, success
/// rates grouped by target type, and (optionally) writes one CSV row per episode.
/// </summary>
/// <remarks>
/// CSV files are written to <c>Application.persistentDataPath/ManateeMetrics/episodes-*.csv</c>
/// (on Windows: <c>%USERPROFILE%/AppData/LocalLow/&lt;company&gt;/&lt;product&gt;/ManateeMetrics</c>). The archived
/// copies under <c>results/</c> come from there and can be summarized with <c>summarize_locomotion.py</c>.
/// </remarks>
[DisallowMultipleComponent]
public sealed class MLocomotionMetrics : MonoBehaviour
{
    /// <summary>How an episode ended: target captured, time limit, too far from the target, or interrupted externally.</summary>
    public enum EpisodeResult { Captured, Timeout, TooFar, Interrupted }
    /// <summary>One CSV row: outcome, timing, distances, reward components and motion quality of an episode.</summary>
    [System.Serializable]
    public struct EpisodeMetrics
    {
        public int episode;
        public EpisodeResult result;
        public bool movingTarget;
        public float duration, totalReward, approachReward, timeReward, terminalReward;
        public float heightReward, headingReward;
        public float pathReward, meanPathDeviation, peakPathDeviation;
        public int trainingStage;
        public string targetSector;
        public float startDistance, finalDistance, closestDistance, travelledMetres, peakSpeed;
        public int heightBand, obstacleContacts, abruptActions, observationCount;
        public float efficiencyReward, meanSpeed, speedDeviation, peakAcceleration, targetTravel;
        public float meanActionChange, pathEfficiency, targetSpeed;
    }
    /// <summary>Aggregated statistics for one group of episodes (e.g. "Moving / Upper band").</summary>
    [System.Serializable]
    public class GroupSummary
    {
        public string group;
        public int completed, captured;
        public float successRate, meanCaptureSeconds, meanSpeed, meanPathEfficiency;
        public int obstacleContacts, abruptActions;
        [System.NonSerialized] public float captureSeconds, speedSum, efficiencySum;
    }
    [SerializeField, HideInInspector] List<GroupSummary> groups = new List<GroupSummary>();
    /// <summary>Logs a one-line summary to the Console at the end of each episode.</summary>
    [Header("Episode metrics (runtime)")]
    public bool logEpisodeSummary = true;
    /// <summary>Appends each finished episode to the CSV file.</summary>
    public bool exportEpisodeCsv = true;
    [SerializeField, HideInInspector] int completedEpisodes, successfulEpisodes;
    [SerializeField, HideInInspector] string metricsCsvPath;
    [SerializeField, HideInInspector] List<EpisodeMetrics> recentEpisodes = new List<EpisodeMetrics>(30);
    /// <summary>Captured / completed episodes in this session.</summary>
    public float SuccessRate => completedEpisodes > 0 ? (float)successfulEpisodes / completedEpisodes : 0f;
    /// <summary>The last 30 episodes.</summary>
    public IReadOnlyList<EpisodeMetrics> RecentEpisodes => recentEpisodes;
    /// <summary>Path of the CSV file of this session (empty until the first row is written).</summary>
    public string MetricsCsvPath => metricsCsvPath;
    /// <summary>Number of completed (not interrupted) episodes.</summary>
    public int FinishedEpisodeCount => completedEpisodes;
    /// <summary>Number of captured episodes.</summary>
    public int SuccessfulEpisodeCount => successfulEpisodes;
    bool csvFailed;
    /// <summary>Clears all counters and starts a new CSV file on the next episode.</summary>
    public void ResetSession()
    {
        completedEpisodes = successfulEpisodes = 0;
        recentEpisodes.Clear();
        groups.Clear();
        metricsCsvPath = string.Empty;
        csvFailed = false;
    }

    /// <summary>Stores an episode entry, updates statistics for completed episodes and exports CSV rows when enabled.</summary>
    public void Record(EpisodeMetrics entry, Object context)
    {
        if (recentEpisodes.Count >= 30) recentEpisodes.RemoveAt(0);
        recentEpisodes.Add(entry);
        if (entry.result != EpisodeResult.Interrupted)
        {
            completedEpisodes++;
            string band = entry.heightBand == 0 ? "Lower" : entry.heightBand == 1 ? "Middle" :
                entry.heightBand == 2 ? "Upper" : "Unclassified";
            string key = band + "/" + (entry.movingTarget ? "Moving" : "Static");
            var group = groups.Find(item => item.group == key);
            if (group == null) { group = new GroupSummary { group = key }; groups.Add(group); }
            group.completed++;
            if (entry.result == EpisodeResult.Captured) { group.captured++; group.captureSeconds += entry.duration; }
            group.successRate = (float)group.captured / group.completed;
            group.meanCaptureSeconds = group.captured > 0 ? group.captureSeconds / group.captured : 0f;
            group.speedSum += entry.meanSpeed; group.efficiencySum += entry.pathEfficiency;
            group.meanSpeed = group.speedSum / group.completed;
            group.meanPathEfficiency = group.efficiencySum / group.completed;
            group.obstacleContacts += entry.obstacleContacts; group.abruptActions += entry.abruptActions;
            if (entry.result == EpisodeResult.Captured) successfulEpisodes++;
            var stats = Academy.Instance.StatsRecorder;
            stats.Add("Manatee/SuccessByBand/" + key, entry.result == EpisodeResult.Captured ? 1f : 0f);
            if (entry.result == EpisodeResult.Captured) stats.Add("Manatee/CaptureSeconds/" + key, entry.duration);
            stats.Add("Manatee/EfficiencyReward", entry.efficiencyReward);
            stats.Add("Manatee/MeanSpeed/" + key, entry.meanSpeed);
            stats.Add("Manatee/SpeedDeviation", entry.speedDeviation);
            stats.Add("Manatee/PeakAcceleration", entry.peakAcceleration);
            stats.Add("Manatee/ObstacleContacts", entry.obstacleContacts);
            stats.Add("Manatee/AbruptActions", entry.abruptActions);
            stats.Add("Manatee/Success", entry.result == EpisodeResult.Captured ? 1f : 0f);
            stats.Add("Manatee/Success/" + entry.targetSector, entry.result == EpisodeResult.Captured ? 1f : 0f);
            stats.Add("Manatee/TrainingStage", entry.trainingStage);
            stats.Add("Manatee/EpisodeSeconds", entry.duration);
            stats.Add("Manatee/ApproachReward", entry.approachReward);
            stats.Add("Manatee/HeightReward", entry.heightReward);
            stats.Add("Manatee/HeadingReward", entry.headingReward);
            stats.Add("Manatee/PathReward", entry.pathReward);
            stats.Add("Manatee/MeanPathDeviation", entry.meanPathDeviation);
            stats.Add("Manatee/PeakPathDeviation", entry.peakPathDeviation);
            stats.Add("Manatee/TerminalReward", entry.terminalReward);
            stats.Add("Manatee/TravelledMetres", entry.travelledMetres);
        }
        if (logEpisodeSummary)
            Debug.Log($"Manatee episode {entry.episode}: {entry.result} | {entry.duration:F2}s | " +
                $"reward={entry.totalReward:F3} (approach={entry.approachReward:F3}, height={entry.heightReward:F3}, heading={entry.headingReward:F3}, path={entry.pathReward:F3}, efficiency={entry.efficiencyReward:F3}, time={entry.timeReward:F3}, terminal={entry.terminalReward:F3}) | " +
                $"travel={entry.travelledMetres:F2}m | success={SuccessRate:P1}", context);
        if (exportEpisodeCsv && !csvFailed) WriteEpisodeCsv(entry, context);
    }

    /// <summary>Creates the CSV file with its header on first use and appends one row (invariant culture).</summary>
    void WriteEpisodeCsv(EpisodeMetrics entry, Object context)
    {
        try
        {
            if (string.IsNullOrEmpty(metricsCsvPath))
            {
                string directory = Path.Combine(Application.persistentDataPath, "ManateeMetrics");
                Directory.CreateDirectory(directory);
                metricsCsvPath = Path.Combine(directory, "episodes-" + System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") +
                    "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
                File.WriteAllText(metricsCsvPath,
                    "episode,result,moving_target,seconds,total_reward,approach_reward,time_reward,terminal_reward,start_distance,final_distance,closest_distance,travelled_metres,peak_speed,height_reward,heading_reward,path_reward,mean_path_deviation,peak_path_deviation,training_stage,target_sector,height_band,efficiency_reward,mean_speed,speed_deviation,peak_acceleration,target_travel,obstacle_contacts,abrupt_actions,mean_action_change,path_efficiency,target_speed,observation_count\n");
            }
            File.AppendAllText(metricsCsvPath, string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R},{11:R},{12:R},{13:R},{14:R},{15:R},{16:R},{17:R},{18},{19},{20},{21:R},{22:R},{23:R},{24:R},{25:R},{26},{27},{28:R},{29:R},{30:R},{31}\n",
                entry.episode, entry.result, entry.movingTarget ? 1 : 0, entry.duration, entry.totalReward,
                entry.approachReward, entry.timeReward, entry.terminalReward, entry.startDistance,
                entry.finalDistance, entry.closestDistance, entry.travelledMetres, entry.peakSpeed,
                entry.heightReward, entry.headingReward, entry.pathReward,
                entry.meanPathDeviation, entry.peakPathDeviation, entry.trainingStage, entry.targetSector,
                entry.heightBand, entry.efficiencyReward, entry.meanSpeed, entry.speedDeviation,
                entry.peakAcceleration, entry.targetTravel, entry.obstacleContacts, entry.abruptActions,
                entry.meanActionChange, entry.pathEfficiency, entry.targetSpeed, entry.observationCount));
        }
        catch (System.Exception exception) when (exception is IOException || exception is System.UnauthorizedAccessException)
        {
            csvFailed = true;
            Debug.LogWarning("Episode CSV export stopped: " + exception.Message, context);
        }
    }

}
