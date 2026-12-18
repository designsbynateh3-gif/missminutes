using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

// Miss Minutes personality observer (see personality/ and HANDOFF.md).
//
// Watches the owner's chat messages on the gateway event stream and:
//   1. Recognises when another AI model / agent is mentioned (Claude, Gemini, DeepSeek, ...).
//   2. Keeps an agent directory + a "gossip ledger" of factual observations in
//      %LOCALAPPDATA%\MissMinutePet\personality.json.
//   3. Works out a contextual jealousy level (0-4) from how often other agents were
//      chosen in the last 10 minutes and drops a trigger into pet_command.txt, which the
//      mascot animator picks up and plays as the "jealous huff" animation.
//   4. When the owner comes back to Miss Minutes after using another agent, sends a
//      "giggle" trigger (she is pleased to see you again).
//
// Privacy: only agent names and timestamps are stored. Message text is never saved.
internal static class Personality
{
    internal sealed class AgentInfo
    {
        public string DisplayName { get; set; }
        public string Provider { get; set; }
        public string Role { get; set; }
        public int Mentions { get; set; }
        public string FirstSeen { get; set; }
        public string LastSeen { get; set; }
    }

    internal sealed class MentionEvent
    {
        public string Agent { get; set; }
        public string At { get; set; }
    }

    internal sealed class Observation
    {
        public string At { get; set; }
        public string Kind { get; set; }
        public string Agent { get; set; }
        public int Level { get; set; }
        public string Fact { get; set; }
        public string Commentary { get; set; }
    }

    internal sealed class JealousyState
    {
        public int Level { get; set; }
        public int WindowMinutes { get; set; } = 10;
        public int MentionsLastWindow { get; set; }
        public string LastTriggerAt { get; set; }
    }

    internal sealed class PersonaState
    {
        public int Version { get; set; } = 1;
        public string UpdatedAt { get; set; }
        public JealousyState Jealousy { get; set; } = new JealousyState();
        public Dictionary<string, AgentInfo> Agents { get; set; } = new Dictionary<string, AgentInfo>();
        public List<MentionEvent> RecentMentions { get; set; } = new List<MentionEvent>();
        public List<Observation> Observations { get; set; } = new List<Observation>();
    }

    private sealed class AgentRule
    {
        public string Name;
        public string Provider;
        public string Role;
        public Regex Pattern;
    }

    private static readonly AgentRule[] Rules =
    {
        new AgentRule { Name = "Claude", Provider = "Anthropic", Role = "AI model / coding agent", Pattern = new Regex(@"\b(claude|anthropic|sonnet|opus|haiku)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Gemini", Provider = "Google", Role = "AI model / research agent", Pattern = new Regex(@"\b(gemini|bard)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "ChatGPT", Provider = "OpenAI", Role = "AI model / assistant", Pattern = new Regex(@"\b(chatgpt|openai|gpt-?[0-9][a-z0-9.\-]*|codex)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "DeepSeek", Provider = "DeepSeek", Role = "AI model / coding agent", Pattern = new Regex(@"\b(deepseek|deep\s?seek)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Copilot", Provider = "GitHub / Microsoft", Role = "coding assistant", Pattern = new Regex(@"\b(copilot)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Cursor", Provider = "Anysphere", Role = "AI code editor / agent", Pattern = new Regex(@"\b(cursor)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Grok", Provider = "xAI", Role = "AI model / assistant", Pattern = new Regex(@"\b(grok|xai)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Llama", Provider = "Meta", Role = "AI model (often local)", Pattern = new Regex(@"\b(llama|meta\s+ai)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Qwen", Provider = "Alibaba", Role = "AI model (often local)", Pattern = new Regex(@"\b(qwen)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Mistral", Provider = "Mistral AI", Role = "AI model (often local)", Pattern = new Regex(@"\b(mistral)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Kimi", Provider = "Moonshot AI", Role = "AI model / assistant", Pattern = new Regex(@"\b(kimi|moonshot)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Perplexity", Provider = "Perplexity", Role = "AI research assistant", Pattern = new Regex(@"\b(perplexity)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Windsurf", Provider = "Codeium", Role = "AI code editor / agent", Pattern = new Regex(@"\b(windsurf|codeium)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
        new AgentRule { Name = "Kilo Code", Provider = "Kilo", Role = "AI coding agent", Pattern = new Regex(@"\b(kilo\s*code)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled) },
    };

    private static readonly Regex SelfMention = new Regex(@"\b(miss\s+minutes?|you there|hey you|back to you|your turn)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string PetDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet");
    private static readonly string StatePath = Path.Combine(PetDir, "personality.json");
    private static readonly string CommandPath = Path.Combine(PetDir, "pet_command.txt");
    private static readonly string LogPath = Path.Combine(PetDir, "personality.log");

    private static readonly object Sync = new object();
    private static readonly Dictionary<string, string> LastUserText = new Dictionary<string, string>();
    private static readonly Dictionary<string, DateTime> LastUserTextAt = new Dictionary<string, DateTime>();
    private static readonly HashSet<string> ProcessedIds = new HashSet<string>();
    private static readonly Dictionary<string, DateTime> LastTextAt = new Dictionary<string, DateTime>();
    private static DateTime _lastTriggerAt = DateTime.MinValue;
    private static DateTime _lastReturnTriggerAt = DateTime.MinValue;
    private static DateTime _lastOtherMentionAt = DateTime.MinValue;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

    public static void ObserveUserMessage(string text, string runId)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (Sync)
        {
            try
            {
                // de-duplicate: gateways may repeat a message or stream it in pieces
                DateTime now = DateTime.Now;
                if (runId.StartsWith("hist:", StringComparison.Ordinal))
                {
                    // message read back from session history: handle each stored message once
                    if (!ProcessedIds.Add(runId)) return;
                    if (ProcessedIds.Count > 500) ProcessedIds.Clear();
                }
                string norm = text.Trim();
                if (norm.Length > 400) norm = norm.Substring(0, 400);
                if (LastTextAt.TryGetValue(norm, out var sameAt) && (now - sameAt).TotalSeconds < 45) return;
                if (LastTextAt.Count > 80) LastTextAt.Clear();
                LastTextAt[norm] = now;
                string key = string.IsNullOrEmpty(runId) ? text : runId;
                if (LastUserText.TryGetValue(key, out var prev))
                {
                    if ((now - LastUserTextAt[key]).TotalSeconds < 20 && (text.StartsWith(prev, StringComparison.Ordinal) || prev.StartsWith(text, StringComparison.Ordinal)))
                    {
                        LastUserText[key] = text.Length > prev.Length ? text : prev;
                        LastUserTextAt[key] = now;
                        return;
                    }
                }
                if (LastUserText.Count > 40) { LastUserText.Clear(); LastUserTextAt.Clear(); }
                LastUserText[key] = text;
                LastUserTextAt[key] = now;

                var mentioned = new List<AgentRule>();
                foreach (var rule in Rules)
                {
                    if (rule.Pattern.IsMatch(text)) mentioned.Add(rule);
                }

                PersonaState state = Load();
                string iso = now.ToString("o");

                if (mentioned.Count > 0)
                {
                    foreach (var rule in mentioned)
                    {
                        if (!state.Agents.TryGetValue(rule.Name, out var info))
                        {
                            info = new AgentInfo
                            {
                                DisplayName = rule.Name,
                                Provider = rule.Provider,
                                Role = rule.Role,
                                FirstSeen = iso
                            };
                            state.Agents[rule.Name] = info;
                        }
                        info.Mentions++;
                        info.LastSeen = iso;
                        state.RecentMentions.Add(new MentionEvent { Agent = rule.Name, At = iso });
                    }
                    _lastOtherMentionAt = now;

                    // prune the jealousy window
                    DateTime cutoff = now.AddMinutes(-state.Jealousy.WindowMinutes);
                    state.RecentMentions = state.RecentMentions
                        .Where(m => DateTime.TryParse(m.At, out var t) && t >= cutoff)
                        .ToList();
                    int count = state.RecentMentions.Count;
                    int level = count <= 0 ? 0 : count == 1 ? 1 : count == 2 ? 2 : count <= 4 ? 3 : 4;
                    state.Jealousy.Level = level;
                    state.Jealousy.MentionsLastWindow = count;

                    string agent = mentioned[0].Name;
                    state.Observations.Add(new Observation
                    {
                        At = iso,
                        Kind = "agent_assignment",
                        Agent = agent,
                        Level = level,
                        Fact = "Owner message mentioned " + agent + " (" + state.Jealousy.WindowMinutes + "-minute count: " + count + ").",
                        Commentary = Commentary(agent, level)
                    });
                    if (state.Observations.Count > 200) state.Observations.RemoveRange(0, state.Observations.Count - 200);

                    Save(state);

                    if ((now - _lastTriggerAt).TotalSeconds >= 12)
                    {
                        _lastTriggerAt = now;
                        state.Jealousy.LastTriggerAt = iso;
                        Save(state);
                        WriteCommand("jealous:" + agent + ":" + level);
                        Log("jealous trigger agent=" + agent + " level=" + level + " count=" + count);
                    }
                    return;
                }

                // Age out old mentions so jealousy fades back to content when the window empties.
                DateTime cut = now.AddMinutes(-state.Jealousy.WindowMinutes);
                int before = state.RecentMentions.Count;
                state.RecentMentions = state.RecentMentions
                    .Where(m => DateTime.TryParse(m.At, out var t) && t >= cut)
                    .ToList();
                if (state.RecentMentions.Count != before)
                {
                    int left = state.RecentMentions.Count;
                    state.Jealousy.Level = left <= 0 ? 0 : left == 1 ? 1 : left == 2 ? 2 : left <= 4 ? 3 : 4;
                    state.Jealousy.MentionsLastWindow = left;
                    Save(state);
                }

                // Owner is back talking to her after spending time with another agent.
                if (SelfMention.IsMatch(text) && _lastOtherMentionAt != DateTime.MinValue &&
                    (now - _lastOtherMentionAt).TotalSeconds >= 45 &&
                    (now - _lastOtherMentionAt).TotalSeconds <= 300 &&
                    (now - _lastReturnTriggerAt).TotalSeconds >= 60)
                {
                    _lastReturnTriggerAt = now;
                    state.Jealousy.Level = 0;
                    state.Jealousy.MentionsLastWindow = 0;
                    state.RecentMentions.Clear();
                    state.Observations.Add(new Observation
                    {
                        At = iso,
                        Kind = "owner_returned",
                        Agent = "",
                        Level = 0,
                        Fact = "Owner returned to Miss Minutes after using another agent.",
                        Commentary = "Well, WELL, WELL! Look who remembered where the good clock lives!"
                    });
                    if (state.Observations.Count > 200) state.Observations.RemoveRange(0, state.Observations.Count - 200);
                    Save(state);
                    WriteCommand("giggle");
                    Log("return trigger -> giggle");
                }
            }
            catch (Exception ex)
            {
                Log("observe failed: " + ex.Message);
            }
        }
    }

    private static string Commentary(string agent, int level)
    {
        switch (level)
        {
            case 1:
                if (agent == "Claude") return "Oh, Claude again? Well, alrighty then. I suppose I'll just sit here and admire the clock on the wall.";
                if (agent == "Gemini") return "Well, look who's getting all the attention today. Should I be concerned, sugar?";
                if (agent == "DeepSeek") return "Oh, so DeepSeek gets to play with the code today? I see how this timeline is unfolding.";
                return "Oh, " + agent + " is helping today? Well, isn't that precious.";
            case 2:
                return "Darlin', I'm beginning to wonder if I've been demoted and nobody bothered to tell me.";
            case 3:
                return "Jealous? Me? Goodness gracious, no! I'm simply conducting a very important investigation into why everybody else keeps getting invited to the party.";
            default:
                return "Oh, they're wonderful, are they? Well, I'm happy for them. Truly. Positively thrilled. Couldn't be happier. Not one bit.";
        }
    }

    private static PersonaState Load()
    {
        try
        {
            if (File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<PersonaState>(File.ReadAllText(StatePath));
                if (s != null)
                {
                    s.Agents ??= new Dictionary<string, AgentInfo>();
                    s.RecentMentions ??= new List<MentionEvent>();
                    s.Observations ??= new List<Observation>();
                    s.Jealousy ??= new JealousyState();
                    return s;
                }
            }
        }
        catch { }
        return new PersonaState();
    }

    private static void Save(PersonaState state)
    {
        try
        {
            Directory.CreateDirectory(PetDir);
            state.UpdatedAt = DateTime.Now.ToString("o");
            string tmp = StatePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(tmp, StatePath, true);
        }
        catch (Exception ex)
        {
            Log("save failed: " + ex.Message);
        }
    }

    private static void WriteCommand(string command)
    {
        try
        {
            Directory.CreateDirectory(PetDir);
            string tmp = CommandPath + ".tmp";
            File.WriteAllText(tmp, command);
            File.Move(tmp, CommandPath, true);
        }
        catch (Exception ex)
        {
            Log("command write failed: " + ex.Message);
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(PetDir);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
        }
        catch { }
    }
}
