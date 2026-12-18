using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Pulp.Pulpifier;

public class ImageMetadata(int pulpLine) {
	public int PulpLine { get; } = pulpLine;
	public int? ForegroundPulpLine { get; set; }
}

internal enum Modifier {
	Margin = 1,
	Joined = 2,
	NoSpace = 3,
	AllowBreak = 4,
	Dialogue = 5,
	NoSpeaker = 7,
}

public readonly record struct ViewScale(int? Width, int? Height, int? Top);

public readonly record struct FrameNarrative(string Background, string Speaker, string SpeakerName, string SpeakerImage, int Start, int? Depth);

public static partial class Compiler {
	public static bool TryBuildHtml(string rawText, string pulpText, out string html) {
		try {
			html = BuildHtml(rawText, pulpText);
			return true;
		} catch (Exception e) {
			html = "";
			return false;
		}
	}

	public static string BuildHtml(string rawText, string pulpText) => BuildHtml(rawText, pulpText, out _);

	public static string BuildHtml(string rawText, string pulpText, out Dictionary<string, ImageMetadata> imageFiles, string imageExtension = "webp") {
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("<div id='app'></div>");
		sb.AppendLine("<style>");
		sb.Append(ReadResource("style.css"));
		sb.Append("</style>");
		sb.Append("<svg width='0' height='0'><filter id='green-desmudger'><feColorMatrix in='SourceGraphic' type='matrix' values='0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 -2 4.3 0 0 -1' result='green-mask' /><feComponentTransfer in='SourceGraphic' result='green-func'><feFuncR type='linear' slope='1.3' /><feFuncG type='table' tableValues='0 0.2 0.4 0.6 0.75 0.9' /><feFuncB type='table' tableValues='0 0.2 0.4 0.6 0.85 1.3' /></feComponentTransfer><feComposite in='green-func' in2='green-mask' operator='in' result='green-fix' /><feComposite in='green-fix' in2='SourceGraphic' operator='over' result='green-done' /><feColorMatrix in='green-done' type='matrix' values='0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 -1 2 -1 0 0' result='green-mask-2' /><feComponentTransfer in='green-done' result='green-func-2'><feFuncR type='linear' slope='1.2' /><feFuncG type='linear' slope='0.95' /></feComponentTransfer><feComposite in='green-func-2' in2='green-mask-2' operator='in' result='green-fix-2' /><feComposite in='green-fix-2' in2='green-done' operator='over' result='green-done-2' /><feColorMatrix in='green-done-2' type='matrix' values='0 0 0 0 0 0 0 0 0 0 0 0 0 0 0 2 -1 -1 0 0' result='red-mask' /><feComponentTransfer in='green-done-2' result='red-func'><feFuncR type='linear' slope='0.9' /> </feComponentTransfer><feComposite in='red-func' in2='red-mask' operator='in' result='red-fix' /><feComposite in='red-fix' in2='green-done-2' operator='over' /></filter></svg>");
		sb.Append("<svg width='0' height='0'><filter id='browsers-suck'><feConvolveMatrix order='1,1' kernelMatrix='1' /></filter></svg>");
		sb.Append("<script>let i = 0; const htmlArr = [");

		StringBuilder styleBuilder = new StringBuilder();

		string[] rawLines = rawText.Split('\n');
		string[] pulpLines = pulpText.Split('\n');

		bool speakerCounterEnabled = true;
		bool thinkerAsSpeaker = false;
		bool noExpressions = false;
		Dictionary<string, string> characterNames = new() { { "author", "" } };
		Dictionary<string, string> characterExpressions = new();
		Dictionary<string, int> characterExpressionCounters = new();
		Dictionary<string, string> characterAges = new();
		Dictionary<string, string[]> characterExtras = new();
		Dictionary<string, string> characterFilters = new();
		HashSet<string> characterZooms = new();
		List<string> backgrounds = new();
		List<string> imageHtmls = new();
		List<int> backgroundIds = new();
		List<string> speakers = new();
		imageFiles = new();
		List<string> headers = new();
		string[] activeCharacters = [];
		HashSet<string> backgroundNames = new();
		Dictionary<string, string> backgroundFilters = new();
		string transitionFilter = "";
		string activeSpeaker = "";
		string activeThinker = "";
		string activeBackground = "";
		string activeObject = "";
		ViewScale? viewScale = null;
		Dictionary<Modifier, int> modifiers = new();
		string joinedLine = "";
		Dictionary<string, string> characterCounterOverrides = new();
		bool singleQuoteEnding = false;
		Stack<FrameNarrative> frameNarratives = new();
		List<string> frameNarrativeStrings = new();
		int? oHeight = null;

		int r = 0, p = 0;
		try {
			while (r < rawLines.Length) {
				ThrowIfContainsInvalidChars(rawLines[r]);
				string rawLine = rawLines[r].Replace("\uFEFF", string.Empty).Replace("\u200A…", "…").Replace("\u00a0", " ").Replace("“\u200a’", "“’").Replace("“\u200a‘", "“‘").Replace("’\u200a”", "’”") + ' ';
				if (!rawLine.StartsWith('#')) {
					rawLine = rawLine.Replace("<br>", "");
				}
				if (rawLine == " ") throw new Exception("Empty raw line.");
				if (rawLines[r + 1] != string.Empty) throw new Exception("Missing raw line break.");
				if (joinedLine != "" || modifiers.ContainsKey(Modifier.AllowBreak) || modifiers.ContainsKey(Modifier.Joined)) throw new Exception("Bad modifier across paragraph break.");

				string constructedLine = string.Empty;
				while (rawLine != constructedLine || (r + 2 == rawLines.Length && p < pulpLines.Length)) {
					if (p >= pulpLines.Length - 2) throw new Exception("Early pulp end.");

					if (!rawLine.StartsWith(constructedLine, StringComparison.Ordinal)) {
						string diffError = string.Empty;
						for (int i = 0; diffError == string.Empty && i < rawLine.Length && i < constructedLine.Length; i++) {
							if (rawLine[i] != constructedLine[i]) {
								diffError = $"\nDiff: {i}\n\nChar: '{rawLine[i]}' ({(int)rawLine[i]}) vs '{constructedLine[i]}' ({(int)constructedLine[i]})\n";
							}
						}
						string error = constructedLine.StartsWith(rawLine) ? "Paragraph-spanning pulp line." : "Mismatched pulp line.";
						throw new Exception($"{error}\nBook: {rawLine}\n\nPulp: {constructedLine}\n{diffError}");
					}

					if (constructedLine != string.Empty && !modifiers.ContainsKey(Modifier.Joined) && !modifiers.ContainsKey(Modifier.AllowBreak) && !(Regex.IsMatch(constructedLine, "[\\.!?:;—…]['’\\\"”\\*\\)\\]]* $") || (constructedLine.EndsWith(", ", StringComparison.Ordinal) && IsOpenQuote(rawLine[constructedLine.Length])))) {
						throw new Exception("Line break in the middle of a sentence.");
					}

					string pulpLine = pulpLines[p].Replace("\uFEFF", string.Empty).Replace("\u200A…", "…").Replace("\u00a0", " ").Replace("“\u200a’", "“’").Replace("“\u200a‘", "“‘").Replace("’\u200a”", "’”");
					pulpLine = Regex.Replace(pulpLine, "<d>.*?</d>", "");

					string cleanPulpLine = Regex.Replace(pulpLine, "<[ef]>.*?</[ef]>", "");
					ThrowIfContainsUnsupportedFontChars(cleanPulpLine);
					cleanPulpLine = Regex.Replace(cleanPulpLine, "<div( class='[\\w ]+')?>(.*?)</div>", "$2");
					cleanPulpLine = Regex.Replace(cleanPulpLine, "<span( class='[\\w ]+')?>(.*?)</span>", "$2");
					cleanPulpLine = Regex.Replace(cleanPulpLine, "<u>(.*?)</u>", "$1");
					cleanPulpLine = cleanPulpLine.Replace("&nbsp;", " ");
					if (cleanPulpLine == "") {
						if (pulpLine == "") throw new Exception("Should only have empty lines if there are editor's notes.");
					} else if (singleQuoteEnding && !cleanPulpLine.StartsWith("“‘")) {
						throw new Exception("Failed to continue single quotes.");
					} else {
						singleQuoteEnding = false;
						if (constructedLine.Count(c => c == '"') % 2 == 1 && !cleanPulpLine.StartsWith('"')) throw new Exception("Pulp line should continue ongoing quote.");
						string constructionPulpLine = cleanPulpLine;
						if (constructionPulpLine.StartsWith('#') && rawLine.StartsWith('#') && constructedLine == "" && constructionPulpLine.Contains("<br>")) {
							if (!rawLine.Contains("<br>")) {
								constructionPulpLine = constructionPulpLine.Replace("<br>", ". ");
							}
						} else {
							constructionPulpLine = constructionPulpLine.Replace("<br>", "");
						}
						if ((constructionPulpLine.StartsWith('"') && rawLine[constructedLine.Length] != '"') || (constructionPulpLine.StartsWith('“') && rawLine[constructedLine.Length] != '“')) {
							constructionPulpLine = constructionPulpLine[1..];
							if (constructionPulpLine.StartsWith('‘') && rawLine[constructedLine.Length] != '‘') {
								constructionPulpLine = constructionPulpLine[1..];
							}
						}
						if ((constructionPulpLine.EndsWith('"') && rawLine[constructedLine.Length + constructionPulpLine.Length - 1] != '"') || (constructionPulpLine.EndsWith('”') && rawLine[constructedLine.Length + constructionPulpLine.Length - 1] != '”')) {
							constructionPulpLine = constructionPulpLine[..^1];
							if (constructionPulpLine.EndsWith('’') && rawLine[constructedLine.Length + constructionPulpLine.Length - 1] != '’') {
								constructionPulpLine = constructionPulpLine[..^1];
								singleQuoteEnding = true;
							}
						}
						constructedLine += constructionPulpLine + ' ';
					}

					if (cleanPulpLine.Count(c => c == '"') % 2 == 1) throw new Exception("Unmatched quotes in pulp line.");
					if (cleanPulpLine.Count(c => c == '“') != cleanPulpLine.Count(c => c == '”')) throw new Exception("Unmatched quotes in pulp line.");
					if (cleanPulpLine.Count(c => c == '‘') > cleanPulpLine.Count(c => c == '’')) throw new Exception("Unmatched single quotes in pulp line.");

					if (pulpLines[p + 2] != string.Empty) throw new Exception("Missing pulp line break.");

					string? speakerCounterOverride = null;
					characterCounterOverrides.Clear();

					foreach (KeyValuePair<Modifier, int> kvp in modifiers.ToList()) {
						if (kvp.Value == 1) {
							modifiers.Remove(kvp.Key);
						} else if (kvp.Value > 1) {
							modifiers[kvp.Key] = kvp.Value - 1;
						}
					}

					string[] metadata = pulpLines[p + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
					foreach (string data in metadata) {
						string[] kvp = data.Split('=');
						if (kvp.Length < 2) throw new Exception("Missing equal sign.");
						if (kvp.Length > 2) throw new Exception("Extra equal sign.");
						string key = kvp[0];
						string value = kvp[1];

						switch (key[0]) {
							case 'n':
								string name = key.Split(':')[1];
								if (string.Equals(name, "none", StringComparison.OrdinalIgnoreCase)) throw new Exception("Forbidden name.");
								if (!Regex.IsMatch(name, "^[a-z0-9]+$")) throw new Exception("Identifier should be entirely lowercase letters and/or numbers. (^[a-z0-9]+$)");
								characterNames[name] = value;
								break;
							case 'c':
								ThrowIfBadKey(key);
								if (value == "") {
									activeCharacters = [];
								} else {
									string[] characters = value.Split(',');
									if (characters.Length > 5) throw new Exception("Unsupported number of characters");
									if (characters.Any(c => c != "" && !characterNames.ContainsKey(c))) throw new Exception("Missing character name.");
									if (characters.Any(c => c == "author")) throw new Exception("Author can't be non-thinker.");
									activeCharacters = characters;
								}
								break;
							case 'o':
								ThrowIfBadKey(key);
								string[] ovals = value.Split(',');
								if (ovals.Length > 2) throw new Exception("Too many object values.");
								if (ovals[0] != activeObject) {
									transitionFilter = "fade";
								}
								activeObject = ovals[0];
								oHeight = ovals.Length > 1 ? int.Parse(ovals[1]) : null;
								break;
							case 'b':
								ThrowIfBadKey(key);
								activeBackground = value;
								backgroundNames.Add(activeBackground);
								break;
							case 'r':
								ThrowIfBadKey(key);
								if (frameNarratives.Count > 0) throw new Exception("Reset without ending frame narratives.");
								activeBackground = value;
								characterExtras.Clear();
								characterExpressions.Clear();
								characterExpressionCounters.Clear();
								characterFilters.Clear();
								backgroundFilters.Clear();
								activeSpeaker = "";
								activeThinker = "";
								activeObject = "";
								activeCharacters = [];
								viewScale = null;
								modifiers.Clear();
								oHeight = null;
								break;
							case 'e':
								if (!Regex.IsMatch(value, "^[a-z]*$")) throw new Exception("Unexpected expression name.");
								string keyname = key.Split(':')[1];
								characterExpressions.TryGetValue(keyname, out string? prevValue);
								SetCharacterAttribute(key, value, characterNames, characterExpressions);
								if (prevValue != value && !(IsNeutralExpression(prevValue) && IsNeutralExpression(value))) characterExpressionCounters.Remove(keyname);
								break;
							case 'a':
								SetCharacterAttribute(key, value, characterNames, characterAges);
								characterExpressionCounters.Remove(key.Split(':')[1]);
								break;
							case 'x':
								string[] extras = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
								extras.Sort();
								SetCharacterAttribute(key, extras, characterNames, characterExtras);
								characterExpressionCounters.Remove(key.Split(':')[1]);
								break;
							case 's':
								ThrowIfBadKey(key);
								if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase)) value = "";
								if (value != "" && !characterNames.ContainsKey(value)) throw new Exception("Missing character name for speaker.");
								activeSpeaker = value;
								if (thinkerAsSpeaker && activeThinker != "") throw new Exception("Need to reset thinker before setting speaker in thinker-as-speaker mode.");
								break;
							case 't':
								ThrowIfBadKey(key);
								if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase)) value = "";
								if (value != "" && !characterNames.ContainsKey(value)) throw new Exception("Missing character name for thinker.");
								if (thinkerAsSpeaker) {
									if (activeSpeaker != activeThinker) throw new Exception("Need to sync thinker and speaker before setting thinker in thinker-as-speaker mode.");
									activeSpeaker = value;
								}
								activeThinker = value;
								break;
							case 'z':
								string zn = key.Split(':')[1];
								if (!characterNames.ContainsKey(zn.Split('-')[0])) throw new Exception($"Missing character name \"{zn}\" for zoom.");
								if (!characterZooms.Add(zn)) throw new Exception("Can't add already added zoom.");
								string[] zvals = value.Split(',');
								if (zvals.Length > 4) throw new Exception("Too many z args.");

								int zzoom = zvals[0] == "" ? 100 : int.Parse(zvals[0]);
								styleBuilder.AppendLine($".characters > img[src^='images/c-{zn}.'], .characters > img[src^='images/c-{zn}-'] {{ height: calc({zzoom}% * 13 / 10) {(zn.Contains("-a") ? "!important" : "")}; }}");

								if (zvals.Length >= 4 && zvals[3] != "") zzoom = int.Parse(zvals[3]);
								int zx = (zvals.Length < 2 || zvals[1] == "") ? 50 : int.Parse(zvals[1]);
								float zy = (zvals.Length < 3 || zvals[2] == "") ? 9 : float.Parse(zvals[2]) * 0.75f + 9;
								string zcss = $"background-size: calc({zzoom}em * 3 / 5) {(zn.Contains("-a") ? "!important" : "")}; --offsetX: {zx}% {(zn.Contains("-a") ? "!important" : "")}; --offsetY: {zy}em {(zn.Contains("-a") ? "!important" : "")};";
								styleBuilder.AppendLine($".speaker-back[style*='images/c-{zn}.'], .speaker-back[style*='images/c-{zn}-'] {{ {zcss}; }}");
								break;
							case 'f':
								string filterValue = Regex.Replace(value, @"blur\((\d+)px\)", "blur(calc($1 / 15 * var(--vwUnit)))");
								if (value.Contains("blur") && value == filterValue) throw new Exception("Bad blur filter fixup.");

								if (key.StartsWith("f:c:")) {
									SetCharacterAttribute(key.Substring(2), filterValue, characterNames, characterFilters);
								} else if (key.StartsWith("f:b:")) {
									SetAttribute(key.Substring(2), filterValue, backgroundNames, backgroundFilters);
								} else if (key == "f") {
									if (value != "fade" && value != "lightning" && value != "blood" && value != "hit") {
										throw new Exception($"Invalid custom filter name: \"{value}\"");
									}
									transitionFilter = value;
								} else {
									throw new Exception($"Invalid filter key \"{key}\".");
								}
								break;
							case 'v':
								if (value == "") {
									viewScale = null;
								} else {
									string[] viewScaleParts = value.Split(',');
									if (viewScaleParts.Length > 3) throw new Exception("Too many v args.");
									viewScale = new ViewScale {
										Width = viewScaleParts[0] == "" ? null : int.Parse(viewScaleParts[0]),
										Height = (viewScaleParts.Length < 2 || viewScaleParts[1] == "") ? null : int.Parse(viewScaleParts[1]),
										Top = (viewScaleParts.Length < 3 || viewScaleParts[2] == "") ? null : int.Parse(viewScaleParts[2]),
									};
								}
								break;
							case 'h':
								if (p != 0) throw new Exception("Header settings can only be declared on the first pulp line.");
								if (value == "no-speaker-counter") speakerCounterEnabled = false;
								if (value == "thinker-as-speaker") thinkerAsSpeaker = true;
								if (value == "no-expressions") noExpressions = true;
								break;
							case 'm':
								string[] modValues = value.Split(',');
								string modKey = modValues[0];
								int modLen = modValues.Length > 1 ? int.Parse(modValues[1]) : -1;
								if (modKey == "margin") {
									modifiers[Modifier.Margin] = modLen;
								} else if (modKey == "joined") {
									modifiers[Modifier.Joined] = modLen;
								} else if (modKey == "nospace") {
									modifiers[Modifier.NoSpace] = modLen;
								} else if (modKey == "allowbreak" || modKey == "break") {
									modifiers[Modifier.AllowBreak] = modLen;
								} else if (modKey == "dialogue") {
									modifiers[Modifier.Dialogue] = modLen;
								} else if (modKey == "nospeaker") {
									modifiers[Modifier.NoSpeaker] = modLen;
								} else if (modKey == "" || modKey == "none") {
									modifiers.Clear();
								} else throw new Exception("Bad modifier value.");
								break;
							case 'i':
								if (value != "" && value != "1" && value != "2" && value != "3") throw new Exception("Invalid variation override.");
								string[] iparts = key.Split(':');
								if (iparts.Length == 1) {
									speakerCounterOverride = value;
								} else {
									characterCounterOverrides[iparts[1]] = value;
								}
								break;
							case 'g':
								if (value == "") {
									FrameNarrative frameNarrative = frameNarratives.Pop();
									frameNarrativeStrings.Add($"['{frameNarrative.Background}','{frameNarrative.Speaker}','{frameNarrative.SpeakerName}',{frameNarrative.Start},{p / 3},'{frameNarrative.SpeakerImage}']");
									activeBackground = frameNarrative.Background;
									activeSpeaker = frameNarrative.Speaker;
								} else {
									if (frameNarratives.Count >= 2) throw new Exception("Unsupported number of nested frame narratives.");
									if (activeThinker != "" || activeCharacters.Length > 0 || activeObject != "") throw new Exception("Unsupported frame narrative context.");
									string frameSpeakerName = activeSpeaker == "" ? "" : characterNames[activeSpeaker];
									string frameSpeakerFile = activeSpeaker == "" ? "" : speakers.Last();
									if (activeSpeaker != "" && !frameSpeakerFile.StartsWith("c-" + activeSpeaker)) throw new Exception($"Bad frame speaker: \"{frameSpeakerFile}\".");
									string[] gvals = value.Split(',');
									int? depth = gvals.Length > 1 ? int.Parse(gvals[1]) : null;
									if (depth.HasValue && depth != 1) throw new Exception("Only depth of 1 supported.");
									frameNarratives.Push(new FrameNarrative(activeBackground, activeSpeaker, frameSpeakerName, frameSpeakerFile, p / 3, depth));
									activeBackground = gvals[0];
									backgroundNames.Add(activeBackground);
									activeSpeaker = "";
								}
								transitionFilter = "fade";
								break;
							default: throw new Exception($"Unrecognized key: '{key}'.");
						}
					}

					if (activeBackground.Contains(',')) throw new Exception("Bad background name.");
					string backgroundFullName = activeBackground;
					imageFiles.TryAdd("b-" + backgroundFullName, new ImageMetadata(p));
					if (activeCharacters.Length > 0) imageFiles["b-" + backgroundFullName].ForegroundPulpLine ??= p;
					if (backgroundFilters.TryGetValue(activeBackground, out string bfilter) && bfilter != "") {
						backgroundFullName += ";" + bfilter;
						if (transitionFilter == "fade") {
							backgroundFullName += ";fade";
							transitionFilter = "";
						} else if (transitionFilter != "") throw new Exception("Custom filter and transition filter at the same time not allowed (except for fade).");
					} else if (transitionFilter != "") {
						backgroundFullName += ";;" + transitionFilter;
						transitionFilter = "";
					}
					int bIndex = backgrounds.IndexOf(backgroundFullName);
					if (bIndex == -1) {
						bIndex = backgrounds.Count;
						backgrounds.Add(backgroundFullName);
					}
					backgroundIds.Add(bIndex);

					foreach (string counterKey in characterExpressionCounters.Keys) {
						if (counterKey != activeSpeaker && activeCharacters.All(ac => ac != counterKey)) {
							 characterExpressionCounters.Remove(counterKey);
						}
					}

					if (activeSpeaker != "") {
						characterExpressionCounters.TryGetValue(activeSpeaker, out int expressionCounter);
						characterExpressionCounters[activeSpeaker] = expressionCounter + 1;
					}

					if (characterCounterOverrides.Keys.Any(c => c != activeSpeaker && !activeCharacters.Contains(c))) throw new Exception("Bad character override.");
					if (speakerCounterOverride != null) {
						if (activeSpeaker != "") {
							characterCounterOverrides[activeSpeaker] = speakerCounterOverride;
						} else if (activeThinker != "") {
							characterCounterOverrides[activeThinker] = speakerCounterOverride;
						} else {
							throw new Exception("Bad speaker override.");
						}
					}

					string directory = "images/";
					StringBuilder images = new();
					if (activeCharacters.Length > 0) {
						images.Append("<div class='characters'");
						if (viewScale != null) {
							images.Append(" style='");
							if (viewScale.Value.Width != null) images.Append($"width:{viewScale.Value.Width}%;");
							if (viewScale.Value.Height != null) images.Append($"height:{viewScale.Value.Height}%;");
							if (viewScale.Value.Top != null) images.Append($"top:{viewScale.Value.Top}%;");
							images.Append('\'');
						}
						images.Append('>');

						int denominator = activeCharacters.Length + 1;
						for (int i = 0; i < activeCharacters.Length; i++) {
							string name = activeCharacters[i];
							if (name != "") {
								if (name.Contains('!')) throw new Exception("Name should not contain exclamations.");
								string file = GetCharacterFile(name, characterAges, characterExpressions, characterExpressionCounters, characterExtras, activeSpeaker, activeThinker, speakerCounterEnabled, noExpressions, characterCounterOverrides);
								imageFiles.TryAdd(file, new ImageMetadata(p));
								imageFiles[file].ForegroundPulpLine ??= p;
								images.Append($"<img src='{directory}{file}.{imageExtension}' class='p-{i + 1}/{denominator}' ");
								if (characterFilters.TryGetValue(name, out string filter) && name != "") {
									images.Append($"style='filter:{filter}' ");
								}

								images.Append("/>");
							}
						}

						images.Append("</div>");
					}

					if (activeObject != "") {
						string file = "o-" + activeObject;
						imageFiles.TryAdd(file, new ImageMetadata(p));
						string oVar = oHeight.HasValue ? $"style='--oHeight: {oHeight.Value}'" : "";
						images.Append($"<img src='{directory}{file}.{imageExtension}' class='c' {oVar} />");
					}
					imageHtmls.Add(images.ToString());

					List<string> htmlParts = new();
					string[] parts = Regex.Split(joinedLine + pulpLine, @"(<e>(.*?)</e>)", RegexOptions.Singleline);
					bool editorLine = false;
					int frameNarrativeCount = frameNarratives.Count(fn => fn.Depth == 1 || !string.IsNullOrEmpty(fn.Speaker));
					for (int i = 0; i < parts.Length; i++) {
						string part = parts[i];
						if (editorLine) {
							editorLine = false;
							part = BookTag.FormatText(part);
							htmlParts.Add($"<p class='e'>[<span class='upper'>Editor's Note</span>] {part}</p>");
						} else if (part.StartsWith("<e>")) {
							if (!part.EndsWith("</e>")) throw new Exception("Bad editor's note end.");
							editorLine = true;
						} else {
							part = Regex.Replace(part, @"^—+$", "<hr>");

							part = Regex.Replace(part, @"\*\*\*(.*?)\*\*\*", "<i class='upper'>$1</i>");
							part = Regex.Replace(part, @"\*\*(.*?)\*\*", "<span class='upper'>$1</span>");
							part = Regex.Replace(part, @"\*(.*?)\*", "<i>$1</i>");
							part = part.Replace("“‘", "“\u200a‘").Replace("’”", "’\u200a”").Replace("‘“", "‘\u200a“").Replace("”’", "”\u200a’").Replace("“’", "“\u200a’");
							if (!part.Contains("<span class='d'>")) {
								if (frameNarrativeCount == 0) {
									part = Regex.Replace(part, @"“(.*?)”", "<span class='d'>“$1”</span>");
								} else if (frameNarrativeCount == 1) {
									part = Regex.Replace(part, @"‘([^‘]*)’", "<span class='d'>‘$1’</span>");
								} else {
									part = Regex.Replace(part, @"“([^“”]*)”", "<span class='d'>“$1”</span>");
								}
							}

							part = Regex.Replace(part, @"^(#{1,6})\s+(.*)$",m => {
								int level = m.Groups[1].Value.Length;
								string text = m.Groups[2].Value;
								if (text.Contains('|') || text.Contains("<span>")) throw new Exception("Bad header text.");
								headers.Add($"{p / 3}|{level}|{text.Replace("<br>", ": ")}");
								string htmlText = Regex.Replace(text, "<br>(.*)$", "<span>$1</span>");
								if (htmlText.Contains("<br>")) throw new Exception("Rogue line break in heading.");
								if (!text.Contains("<br>") && level > 1) level--;
								return $"<h{level} class='heading'>{htmlText}</h{level}>";
							}, RegexOptions.Singleline);

							if (p == 0 && part.Contains("<br>")) {
								string[] partParts = part.Split("<br>");
								if (partParts.Length != 2 && partParts.Length != 3) throw new Exception("Bad title text.");
								part = "<div class='titletext center'>" + string.Join("<br>", partParts.Select(pp => $"<span>{pp}</span>")) + "</div>";
							}

							htmlParts.Add(part);
						}
					}
					string htmlLine = string.Concat(htmlParts);
					htmlLine = Regex.Replace(htmlLine, "^(.*?)<f>(.*?)</f>(.*?)$", "$1<sup>†</sup>$3<p class='f'><sup>†</sup>$2</p>");
					if (Regex.IsMatch(htmlLine, "</?[ef]>")) throw new Exception("Leaked tag.");
					htmlLine = Regex.Replace(htmlLine, @"(\S)—", "$1&#8288;—");
					htmlLine = Regex.Replace(htmlLine, @"(\s)—(\S)", "$1—&#8288;$2");

					sb.Append('`');
					if (activeSpeaker != "" && activeThinker != "" && !(thinkerAsSpeaker && activeSpeaker == activeThinker)) throw new Exception("Can't have both active speaker and active thinker.");
					if (activeSpeaker != "" && activeThinker == "" && !(cleanPulpLine.Contains('"') || (cleanPulpLine.Contains('“') && cleanPulpLine.Contains('”')))) throw new Exception("Active speaker on a quote-less line.");
					if (frameNarrativeCount > 0) {
						int speakerDepth = frameNarrativeCount + ((activeSpeaker != "" || activeThinker != "") ? 1 : 0);
						if (speakerDepth == 1 && !Regex.IsMatch(cleanPulpLine, "“.+”")) throw new Exception("Active level-1 speaker on a quote-less line.");
						if (speakerDepth == 2 && !Regex.IsMatch(cleanPulpLine, "“[^“]*‘.+’.*”")) throw new Exception("Active level-2 speaker on a (single) quote-less line.");
						if (speakerDepth == 3 && !Regex.IsMatch(cleanPulpLine, "“[^“]*‘[^‘]*“.+”.*’.*”")) throw new Exception("Active level-3 speaker on a (inner double) quote-less line.");
					}
					if (activeSpeaker != "" || activeThinker != "") {
						string active = activeSpeaker != "" ? activeSpeaker : activeThinker;
						string activeName = characterNames[active];
						if (activeName != "") {
							sb.Append($"<b class='speaker'>{characterNames[active]}{(activeThinker != "" ? " (Thinking)" : "")}</b>");
						}

						if (modifiers.ContainsKey(Modifier.NoSpeaker)) {
							speakers.Add("");
						} else {
							string file = GetCharacterFile(active, characterAges, characterExpressions, characterExpressionCounters, characterExtras, activeSpeaker, activeThinker, speakerCounterEnabled, noExpressions, characterCounterOverrides);
							imageFiles.TryAdd(file, new ImageMetadata(p));

							if (activeCharacters.All(c => c != active)) {
								speakers.Add($"{file}.{imageExtension}");
							} else {
								speakers.Add("");
							}
						}
					} else {
						speakers.Add("");
					}
					sb.Append(modifiers.ContainsKey(Modifier.Margin) ? "<div class='margin'>" : "<div>");
					if (modifiers.ContainsKey(Modifier.Dialogue)) sb.Append("<span class='d-signal'></span>");
					sb.Append(htmlLine);
					sb.Append("</div>");
					sb.Append("`, ");

					if (modifiers.ContainsKey(Modifier.Joined)) {
						if (activeSpeaker != "") throw new Exception("Don't join speaker lines.");
						joinedLine += pulpLine + ' ';
					} else {
						joinedLine = "";
					}

					if (modifiers.ContainsKey(Modifier.NoSpace)) {
						if (joinedLine != "") {
							if (!joinedLine.EndsWith(' ')) throw new Exception("Unexpected non-space joined line ending.");
							joinedLine = joinedLine[..^1];
						}
						if (constructedLine != "") {
							if (!constructedLine.EndsWith(' ')) throw new Exception("Unexpected non-space constructed line ending.");
							constructedLine = constructedLine[..^1];
						}
					}

					p += 3;
				}

				r += 2;
			}
			if (p != pulpLines.Length) throw new Exception("Extra pulp lines.");
			if (frameNarratives.Count > 0) throw new Exception("Ended without ending frame narratives.");
		} catch (Exception e) {
			string error = $"Parsing error at raw line {r} and pulp line {p}.\n";
			if (rawLines.Length > r) error += '\n' + rawLines[r] + '\n';
			if (pulpLines.Length > p) error += '\n' + pulpLines[p] + '\n';
			if (pulpLines.Length > p + 1) error += '\n' + pulpLines[p + 1] + '\n';
			throw new Exception(error, e);
		}

		sb.Append("];");
		sb.Append("backgrounds=['");
		sb.Append(string.Join("','", backgrounds));
		sb.Append("'];");
		sb.Append("backgroundIds=[");
		sb.Append(string.Join(",", backgroundIds));
		sb.Append("];");
		sb.Append("imageHtmls=[`");
		sb.Append(string.Join("`,`", imageHtmls));
		sb.Append("`];");
		sb.Append("speakers=['");
		sb.Append(string.Join("','", speakers));
		sb.Append("'];");
		sb.Append("headers=[`");
		sb.Append(string.Join("`,`", headers));
		sb.Append("`];");
		sb.Append("frameNarratives=[");
		sb.Append(string.Join(",", frameNarrativeStrings));
		sb.Append("];");
		sb.Append($"</script><script>const imageExt = '{imageExtension}';");
		sb.Append(ReadResource("script.js"));
		sb.Append("</script><style>");
		sb.Append(styleBuilder);
		sb.Append("</style></div>");
		return sb.ToString();
	}

	private static readonly string?[] ExpressionVariationArr = [null, "2", null, "2", "3", null, "3", "2"];

	private static string GetCharacterFile(string name,  Dictionary<string, string> ages, Dictionary<string, string> expressions, Dictionary<string, int> characterExpressionCounters, Dictionary<string, string[]> extras, string speaker, string thinker, bool speakerCounterEnabled, bool noExpressions, Dictionary<string, string> counterOverrides) {
		string file = "c-" + name;
		if (ages.TryGetValue(name, out string age) && age != string.Empty) file += "-a" + age;
		if (extras.TryGetValue(name, out string[] xarr)) {
			foreach (string extra in xarr) {
				file += "-x" + extra;
			}
		}

		if (!noExpressions) {
			if (expressions.TryGetValue(name, out string? expression) && !IsNeutralExpression(expression)) {
				file += "-e" + expression;
			}

			counterOverrides.TryGetValue(name, out string? expressionVariationOverride);
			if (name == speaker) {
				file += "-s";
				int counterIndex = (characterExpressionCounters[name] - 1) % ExpressionVariationArr.Length;
				if (expressionVariationOverride == "1") throw new Exception("Bad override value.");
				if (speakerCounterEnabled) file += (expressionVariationOverride ?? ExpressionVariationArr[counterIndex] ?? "");
			} else if (characterExpressionCounters.TryGetValue(name, out int counter) || expressionVariationOverride != null) {
				int counterIndex = (counter - 1) % ExpressionVariationArr.Length;
				if (speakerCounterEnabled && expressionVariationOverride != "") file += "-" + (expressionVariationOverride ?? ExpressionVariationArr[counterIndex] ?? "1");
			}
		}

		return file;
	}

	private static bool IsNeutralExpression(string? expression) {
		return string.IsNullOrEmpty(expression) || expression == "neutral";
	}

	private static void SetCharacterAttribute<T, T2>(string key, T value, Dictionary<string, T2> characterNames, Dictionary<string, T> characterAttributes) {
		SetAttribute(key, value, characterNames.Keys, characterAttributes);
	}

	private static void SetAttribute<T>(string key, T value, IEnumerable<string> names, Dictionary<string, T> attributes) {
		string name = key.Split(':')[1];
		if (!names.Contains(name)) throw new Exception($"Missing name \"{name}\" for expression.");
		attributes[name] = value;
	}

	private static bool IsOpenQuote(char c) {
		return c == '"' || c == '“';
	}

	private static readonly char[] InvalidChars = ['`'];
	private static void ThrowIfContainsInvalidChars(string line) {
		if (line.Any(char.IsControl)) throw new Exception("Contains control char.");
		if (line.ContainsAny(InvalidChars)) throw new Exception("Contains invalid char.");
		if (line.Contains("...") || line.Contains(". . .") || line.Contains("--")) throw new Exception("Contains invalid sequence.");
		if (line != line.Trim()) throw new Exception("Contains leading/trailing whitespace.");
	}

	// If more characters are needed, update this regex, and regenerate the fonts files to match:
	// pyftsubset "NotoSerif[wdth,wght].ttf" --unicodes="U+0000-017F,U+0300-03ff,U+2000-206f,U+2150-218b" --layout-features="*" --flavor="woff2" --output-file="NotoSerif-Variable-Pulp.woff2"
	// pyftsubset "NotoSerif-Italic[wdth,wght].ttf" --unicodes="U+0000-017F,U+0300-03ff,U+2000-206f,U+2150-218b" --layout-features="*" --flavor="woff2" --output-file="NotoSerif-Italic-Variable-Pulp.woff2"
	[GeneratedRegex("^[\u0000-\u017f\u0300-\u03ff\u2000-\u206f\u2150-\u218b]*$")]
	private static partial Regex SupportedFontChars();
	private static void ThrowIfContainsUnsupportedFontChars(string line) {
		if (!SupportedFontChars().IsMatch(line)) {
			string error = "Contains character outside font's supported unicode ranges. Non-ASCII chars:";
			foreach (char c in line) {
				if (c > 127) {
					error += $"\n{c} (\\u{((int)c):X4})";
				}
			}
			throw new Exception(error);
		}
	}

	private static void ThrowIfBadKey(string key) {
		if (key.Length != 1) throw new Exception($"Key \"{key}\" should be single letter.");
	}

	internal static string ReadResource(string name)
	{
		Assembly asm = Assembly.GetExecutingAssembly();
		using Stream stream = asm.GetManifestResourceStream("Pulp.Pulpifier." + name);
		using StreamReader reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}

	[GeneratedRegex(@"^c-([^-]+)(-a[^-]+)?((-x[^-]+)+)?(-e[^-]+)?(-s?[123]?)?$")]
	public static partial Regex ImageFilesRegex();
}