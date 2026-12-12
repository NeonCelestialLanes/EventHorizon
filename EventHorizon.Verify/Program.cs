using System.Net;
using EventHorizon;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Persistence;
using EventHorizon.Ui;

var failed = 0;
var root = FindRepo();
var examples = Path.Combine(root, "Examples");

Check("sample event", () =>
{
    var ev = Read<EventDocument>(Path.Combine(examples, "event-starlight.json"));
    var report = Validation.Event(ev, true);
    Require(report.Ok, string.Join(" ", report.Errors));
    Require(ev.EventId == "evt-starlight", "event id");
    Require(ev.Games.Count == 4, "games");
    Require(ev.Schedule.Count == 8, "schedule");
});

Check("whats new", () =>
{
    Require(ReleaseNotes.Releases.Length > 0, "notes");
    Require(ReleaseNotes.Releases[0].Sections.Length > 0, "sections");
    var manifest = File.ReadAllText(Path.Combine(root, "EventHorizon.json"));
    var marker = "\"AssemblyVersion\": \"" + ReleaseNotes.Releases[0].Version + ".";
    Require(manifest.Contains(marker, StringComparison.Ordinal), "manifest version");
});

Check("party template", () =>
{
    var ev = Read<EventDocument>(Path.Combine(examples, "party.json"));
    var report = Validation.Event(ev, true);
    Require(report.Ok, string.Join(" ", report.Errors));
    Require(ev.EventId == "evt-my-party", "event id");
    Require(ChatLines.Yells(ev.Scripts[0].Announcement).Count == 2, "welcome yells");
});

foreach (var file in Directory.GetFiles(examples, "game-*.json"))
{
    Check(Path.GetFileName(file), () =>
    {
        var game = Read<GameTemplate>(file);
        var report = Validation.Game(game);
        Require(report.Ok, string.Join(" ", report.Errors));
    });
}

Check("yearbook", () =>
{
    var template = Read<GameTemplate>(Path.Combine(examples, "game-yearbook.json"));
    var named = new GameInstance { Name = template.Name, TemplateId = template.TemplateId, Category = template.Category };
    Require(Yearbook.Is(named) && !TriviaScore.IsTrivia(named), "yearbook stays off the trivia desk");
    var game = new GameInstance
    {
        Name = "Yearbook: Scrollback!",
        Rounds =
        [
            new GameRound { RoundId = "q1", Title = "100", Prompt = "Which sample?", Choices = ["One", "Two", "Three", "Four"], CorrectAnswer = "B" },
            new GameRound { RoundId = "q2", Title = "1,000", Prompt = "Which way?", Choices = ["North", "South", "East", "West"], CorrectAnswer = "C", HostNotes = "safe" },
            new GameRound { RoundId = "q3", Title = "25,000", Prompt = "Which hour?", Choices = ["Dawn", "Dusk", "Noon", "Night"], CorrectAnswer = "A" },
        ],
    };
    Require(Yearbook.IsSafe(game.Rounds[1]) && !Yearbook.IsSafe(game.Rounds[0]), "a host note marks the safe rung");

    var walked = new GameProgress();
    Yearbook.Desk(walked).Seat = "Nova";
    Require(Yearbook.Walk(game, walked) is not null, "the first rung is not a walk");
    Require(Yearbook.Lock(game, walked, 'B') is null && walked.RoundIndex == 1, "a right answer climbs");
    Require(Yearbook.Walk(game, walked) is null && Yearbook.Bank(game, walked) == "100", "walking keeps the cleared rung");

    var missed = new GameProgress();
    Yearbook.Desk(missed).Seat = "Nova";
    Require(Yearbook.Lock(game, missed, 'A') is null && Yearbook.Desk(missed).Outcome == "miss" && Yearbook.Bank(game, missed) == "nothing", "a miss before a safe rung drops to nothing");

    var dropped = new GameProgress();
    Yearbook.Desk(dropped).Seat = "Nova";
    Require(Yearbook.Lock(game, dropped, 'B') is null, "first rung");
    Require(Yearbook.Lock(game, dropped, 'C') is null && dropped.RoundIndex == 2, "the safe rung is cleared");
    Require(Yearbook.Lock(game, dropped, 'B') is null && Yearbook.Desk(dropped).Outcome == "miss", "a wrong lock ends the run");
    Require(Yearbook.Bank(game, dropped) == "1,000", "a miss drops to the safe rung");

    var won = new GameProgress();
    Yearbook.Desk(won).Seat = "Nova";
    Yearbook.Lock(game, won, 'B');
    Yearbook.Lock(game, won, 'C');
    Require(Yearbook.Lock(game, won, 'A') is null && Yearbook.Desk(won).Outcome == "win" && Yearbook.Bank(game, won) == "25,000", "the last rung clears the ladder");

    var hidden = Yearbook.Hide(game.Rounds[0].Choices, "B", 2);
    Require(hidden.Count == 2 && !hidden.Contains("Two"), "fifty-fifty keeps the right choice");
    var shout = Yearbook.QuestionShout(game, new GameProgress());
    Require(shout.Count > 0 && shout[0].StartsWith("/yell ", StringComparison.Ordinal) && !shout[0].Contains("Correct", StringComparison.Ordinal), "the question shout hides the answer");
    var tell = Yearbook.Tell(game, new GameProgress(), "Bea");
    Require(tell.StartsWith("/tell Bea ", StringComparison.Ordinal) && !tell.StartsWith("/yell ", StringComparison.Ordinal), "phone a friend copies a tell");
    Require(Yearbook.ChoiceOf(game.Rounds[0].Choices, [], "B") == "B" && Yearbook.ChoiceOf(game.Rounds[0].Choices, [], "Two") == "B", "a letter or the choice text counts");
    Require(Yearbook.ChoiceOf(game.Rounds[0].Choices, [], "asking") is null && Yearbook.ChoiceOf(game.Rounds[0].Choices, [], "B please") is null, "a longer word is not a vote");
});

Check("name something", () =>
{
    var template = Read<GameTemplate>(Path.Combine(examples, "game-name-something.json"));
    var named = new GameInstance { Name = template.Name, TemplateId = template.TemplateId, Category = template.Category };
    Require(NameSomething.Is(named) && !TriviaScore.IsTrivia(named), "the survey board stays off the trivia desk");
    var game = new GameInstance
    {
        Name = "Name Something",
        Rounds =
        [
            new GameRound { RoundId = "q1", Prompt = "Name something at a party.", Choices = ["30 Hello", "20 Snack", "10 Door"] },
            new GameRound { RoundId = "q2", Prompt = "Name a snack.", Choices = ["Cake", "Chips"] },
        ],
    };
    var plain = NameSomething.Answers(game.Rounds[1]);
    Require(plain.Count == 2 && plain[0].Points == 60 && plain[0].Label == "Cake" && plain[1].Points == 40, "answers without points get a split");

    var progress = new GameProgress();
    Require(NameSomething.Play(progress, "A") is null, "face-off");
    Require(NameSomething.Pass(progress) is null && NameSomething.View(progress).Playing == "B", "pass before the board starts");
    Require(NameSomething.Reveal(game, progress, 0) is null && NameSomething.View(progress).ScoreB == 30, "one answer pays the team that is playing");
    Require(NameSomething.Pass(progress) is not null, "pass closes once the board starts");
    Require(NameSomething.Hide(progress, 0) is null && NameSomething.View(progress).ScoreB == 0, "put back takes the points back");
    Require(NameSomething.Reveal(game, progress, 0) is null && NameSomething.View(progress).ScoreB == 30, "reveal again");
    Require(NameSomething.Strike(progress) is null && NameSomething.Strike(progress) is null && NameSomething.Strike(progress) is null, "three strikes");
    Require(NameSomething.View(progress).Stealing, "the other team can steal");
    Require(NameSomething.UndoStrike(progress) is null && !NameSomething.View(progress).Stealing && NameSomething.View(progress).Strikes == 2, "undo the third strike");
    Require(NameSomething.Strike(progress) is null, "strike again");
    Require(NameSomething.Reveal(game, progress, 1) is null && NameSomething.View(progress).Awarded == "A" && NameSomething.View(progress).ScoreA == 20 && NameSomething.View(progress).ScoreB == 30, "a steal pays that one answer");

    var missed = new GameProgress();
    NameSomething.Play(missed, "A");
    NameSomething.Reveal(game, missed, 0);
    NameSomething.Strike(missed);
    NameSomething.Strike(missed);
    NameSomething.Strike(missed);
    Require(NameSomething.Miss(game, missed) is null && NameSomething.View(missed).Awarded == "A" && NameSomething.View(missed).ScoreA == 30, "a missed steal keeps the board");
    Require(NameSomething.Next(game, missed) is null && missed.RoundIndex == 1 && NameSomething.View(missed).ScoreA == 30 && NameSomething.View(missed).Revealed.Count == 0, "the next question keeps the score");

    var shout = NameSomething.QuestionShout(game, new GameProgress());
    Require(shout.Count > 0 && shout[0].StartsWith("/yell ", StringComparison.Ordinal) && !shout[0].Contains("Hello", StringComparison.Ordinal), "the question shout hides the board");
});

Check("red rover", () =>
{
    var named = new GameInstance { Name = "Red Rover", TemplateId = "tpl-red-rover", Category = "Party" };
    Require(RedRover.Is(named) && !TriviaScore.IsTrivia(named), "red rover stays off the trivia desk");
    Require(RedRover.YellLine.StartsWith("/yell ", StringComparison.Ordinal) && RedRover.YellLine.Contains("<t>", StringComparison.Ordinal), "the yell keeps the target token");
    Require(RedRover.TryRoll("You roll a 12 (out of 999).", out var you, out var yours) && you is null && yours == 12, "your own roll");
    Require(RedRover.TryRoll("Random! Bea Moss rolls a 8 (1-999).", out var bea, out var beaRoll) && bea == "Bea Moss" && beaRoll == 8, "another player's roll");
    Require(!RedRover.TryRoll("Bea Moss says hello", out _, out _), "ordinary chat is not a roll");

    var progress = new GameProgress();
    RedRover.Arm(progress, "Nova Vale");
    Require(RedRover.Hear(progress, "Bea Moss", 8) && RedRover.View(progress).Other == "Bea Moss" && RedRover.View(progress).OtherRoll == 8, "the other team can roll first");
    Require(RedRover.Hear(progress, "Nova Vale", 40) && RedRover.View(progress).TargetRoll == 40, "the target's roll is kept");
    Require(!RedRover.Hear(progress, "Cal Dee", 3) && !RedRover.Hear(progress, "Nova Vale", 99), "only those two rolls are kept");
    RedRover.ResetRolls(progress);
    var cleared = RedRover.View(progress);
    Require(cleared.Target == "Nova Vale" && cleared.TargetRoll is null && cleared.Other.Length == 0 && cleared.OtherRoll is null, "reset clears the rolls");
});

Check("uno bracket", () =>
{
    var game = new GameInstance
    {
        InstanceId = "gme-uno",
        Formats = [GameFormat.Tournament],
        Tournament = new TournamentBoard { Seats = 4 },
    };
    var progress = new GameProgress();
    foreach (var name in new[] { "Nova", "Rio", "Lake", "Moss", "Rowan" })
        HostController.AddPlayer(progress, name);

    var message = HostController.BuildBracket(game, progress);
    Require(message is null, message ?? "bracket");
    var board = game.Tournament!;
    Require(board.Matches.Count(match => match.Round == 1) == 2, "two opening tables");
    var final = board.Matches.Single(match => match.Round == 2);
    var first = board.Matches.First(match => match.Round == 1);
    HostController.RecordWinner(progress, board, first, first.Players[0]);
    Require(HostController.SeatName(board, final, first.NextSeat!.Value, progress) == first.Players[0], "winner fills the next table");
    Require(progress.Winners.Count == 0, "a table win is not the tournament yet");

    var other = board.Matches.Last(match => match.Round == 1);
    HostController.RecordWinner(progress, board, other, other.Players[0]);
    HostController.RecordWinner(progress, board, final, first.Players[0]);
    Require(progress.Winners.Count == 1 && progress.Winners[0] == first.Players[0], "final names the winner");

    var six = new GameInstance { InstanceId = "gme-uno-six", Formats = [GameFormat.Tournament], Tournament = new TournamentBoard { Seats = 6 } };
    var table = new GameProgress();
    foreach (var name in new[] { "Ana", "Bea", "Cal", "Dee", "Eve", "Fay" })
        HostController.AddPlayer(table, name);
    Require(HostController.BuildBracket(six, table) is null, "six players");
    Require(six.Tournament!.Seats == 6 && six.Tournament.Matches.Count == 1 && six.Tournament.Matches[0].Players.Count == 6, "one table of six");
    var uneven = new GameInstance { InstanceId = "gme-uno-seven", Formats = [GameFormat.Tournament], Tournament = new TournamentBoard { Seats = 6 } };
    var seven = new GameProgress();
    foreach (var name in new[] { "Ana", "Bea", "Cal", "Dee", "Eve", "Fay", "Gia" })
        HostController.AddPlayer(seven, name);
    Require(HostController.BuildBracket(uneven, seven) is null, "seven players");
    var sizes = uneven.Tournament!.Matches.Where(match => match.Round == 1).Select(match => match.Players.Count).OrderBy(count => count).ToList();
    Require(sizes.Count == 2 && sizes[0] == 3 && sizes[1] == 4, "seven players split 3 and 4");
});

Check("uno registration", () =>
{
    Require(UnoTournament.IsSignup("Uno") && UnoTournament.IsSignup(" uno ") && UnoTournament.IsSignup("UNO") && UnoTournament.IsSignup("uno please") && UnoTournament.IsSignup("hey, UNO!"), "capitalization");
    Require(!UnoTournament.IsSignup("hello") && !UnoTournament.IsSignup("union"), "unrelated tells");
    var triviaWord = new GameInstance { Name = "Hall trivia", Category = "Trivia", TellWord = "trivia" };
    Require(TellSignup.Matches(triviaWord, " Trivia ") && TellSignup.Matches(triviaWord, "trivia please") && TellSignup.Matches(triviaWord, "sign me up for TRIVIA"), "trivia tell");
    triviaWord.TellWord = "triva";
    Require(TellSignup.Matches(triviaWord, "TRIVA") && TellSignup.Matches(triviaWord, "I said triva") && !TellSignup.Matches(triviaWord, "trivia"), "custom tell word");
    var unoWord = new GameInstance { Name = "Uno table", Category = "Tabletop", Formats = [GameFormat.Tournament], Tournament = new TournamentBoard() };
    Require(TellSignup.Word(unoWord) == "uno", "blank uno word");
    unoWord.TellWord = "cards";
    Require(TellSignup.Matches(unoWord, "cards") && TellSignup.Matches(unoWord, "I want Cards please") && !TellSignup.Matches(unoWord, "uno"), "replaced uno word");
    var sendWord = new GameInstance { Name = "Send or Delete", Formats = [GameFormat.MultipleChoice, GameFormat.Points], TellWord = "send" };
    Require(TellSignup.Word(sendWord) == "send" && TellSignup.Matches(sendWord, " SEND ") && TellSignup.Matches(sendWord, "SeNd") && TellSignup.Matches(sendWord, "please Send me") && !TellSignup.Matches(sendWord, "delete") && !TellSignup.Matches(sendWord, "sending"), "send tell");
    var truthsWord = new GameInstance { Name = "Two Truths and a Chirp", Formats = [GameFormat.MultipleChoice], TellWord = "truths" };
    Require(TellSignup.Word(truthsWord) == "truths" && TellSignup.Matches(truthsWord, "truths") && TellSignup.Matches(truthsWord, "Truths please") && !TellSignup.Matches(truthsWord, "chirp"), "truths tell");
    var cueScript = new ScriptDocument
    {
        ScriptId = "scr-cues",
        SpokenText = "All right, let's hear our three Chirps!\n\nA: [READ CHIRP A]\n\nB: [READ CHIRP B]\n\nC: [READ CHIRP C]\n\nSo, which one?\n\nAnd the fake Chirp was... [ANSWER]!",
    };
    var cueRound = new GameRound { Choices = ["A: Red glamour.", "B: Named a minion.", "C: Three chairs."] };
    var cue = RoundCue.Paste([cueScript], cueRound);
    Require(cue == "All right, let's hear our three Chirps! A: Red glamour. B: Named a minion. C: Three chairs. So, which one?" && !cue.Contains("[ANSWER]") && !cue.Contains("[READ CHIRP"), cue);
    var filed = new GameRound
    {
        Choices = ["A: Real one", "B: The fake one", "C: Real two"],
        CorrectAnswer = "C",
        Extras = new Dictionary<string, string> { ["fictionalChirp"] = "The fake one", ["fakePositionDraft"] = "B" },
    };
    Require(TwoTruths.Answer(filed) == "B", TwoTruths.Answer(filed));
    var numbered = new GameRound
    {
        Choices = ["1. one real chirp", "2. the fake chirp", "3. another real chirp"],
        CorrectAnswer = "2. the fake chirp",
        Extras = new Dictionary<string, string> { ["fakeNumber"] = "2" },
    };
    Require(TwoTruths.Answer(numbered) == "2" && TwoTruths.Shown(numbered.Choices[1]) == "the fake chirp", TwoTruths.Answer(numbered));
    Require(SendOrDelete.IsVote(" send! ") && SendOrDelete.IsVote("DELETE") && !SendOrDelete.IsVote("I would send this later"), "send or delete shouts");
    var yelled = TwoTruths.RoundYell([cueScript], cueRound);
    Require(yelled.Count > 0 && yelled[0].StartsWith("/yell ", StringComparison.Ordinal) && yelled[0].Contains("Red glamour."), yelled.Count == 0 ? "missing round yell" : yelled[0]);
    Require(TwoTruths.IsRound([cueScript], cueRound, cue) && !TwoTruths.IsRound([cueScript], cueRound, "B"), "the yelled round starts the timer");
    var answerScripts = new List<ScriptDocument>
    {
        cueScript,
        new ScriptDocument { Announcement = "/yell And the fake Chirp was... [ANSWER]! Yes, the other two were actually real." },
    };
    var answerYell = TwoTruths.AnswerYell(answerScripts, filed);
    Require(answerYell.Count > 4 && answerYell.All(line => line.StartsWith("/yell And the fake Chirp was... B!", StringComparison.Ordinal)) && answerYell.Count(line => line.EndsWith("B!", StringComparison.Ordinal)) >= 2 && answerYell.Any(line => line.Contains("A and C were real.")), "answer replies vary");
    var answerCursor = 0;
    var firstAnswer = TwoTruths.NextAnswer(filed, ref answerCursor);
    var secondAnswer = TwoTruths.NextAnswer(filed, ref answerCursor);
    Require(firstAnswer != secondAnswer && answerCursor == 2 && !firstAnswer.Contains("people's heads"), "each copy is a different reply");
    Require(TwoTruths.IsAnswer(answerScripts, filed, firstAnswer) && TwoTruths.IsAnswer(answerScripts, filed, answerYell[0]) && !TwoTruths.IsAnswer(answerScripts, filed, "B"), "the answer yell is not a player answer");
    var ranked = new GameProgress();
    HostController.AddPlayer(ranked, "Nova");
    HostController.AddPlayer(ranked, "Bea");
    HostController.AddPlayer(ranked, "Rio");
    ranked.Players[0].Score = 2;
    ranked.Players[1].Score = 2;
    ranked.Players[2].Score = 1;
    var truthBoard = TwoTruths.Board(ranked);
    Require(truthBoard.Count == 3 && truthBoard[0].Rank == 1 && truthBoard[1].Rank == 1 && truthBoard[2].Rank == 3 && truthBoard[2].Label == "Rio", "two truths leaderboard");
    var truthTop = TwoTruths.TopThree(truthBoard, 4, 11);
    Require(truthTop.Count > 0 && truthTop[0].StartsWith("/yell TWO TRUTHS LEADERBOARD!", StringComparison.Ordinal) && truthTop[0].Contains("Bea") && truthTop[0].Contains("Rio"), truthTop.Count == 0 ? "missing leaderboard" : truthTop[0]);
    var truthNow = TwoTruths.Standings(truthBoard, 11);
    Require(truthNow.Count == 1 && truthNow[0].Contains("tied for first") && truthNow[0].StartsWith("/yell ", StringComparison.Ordinal), truthNow.Count == 0 ? "missing standings" : truthNow[0]);
    var truthScripts = new List<ScriptDocument> { new() { ScriptId = "scr-truths-cues-chat-7", Title = "Two Truths winner", Announcement = "/yell Congratulations to [WINNER]! You've just won yourself 1,250 AC!" } };
    var truthWin = TwoTruths.WinnerYell(truthScripts, [new TruthRow(1, "Rio", 1)]);
    Require(truthWin.Count == 1 && truthWin[0] == "/yell Congratulations to Rio! You've just won yourself 1,250 AC!", truthWin.Count == 0 ? "missing winner" : truthWin[0]);
    var truthTie = TwoTruths.WinnerYell(truthScripts, truthBoard.Take(2).ToList());
    Require(truthTie.Count == 1 && truthTie[0].Contains("tied") && !truthTie[0].Contains("[WINNER]"), truthTie.Count == 0 ? "missing tie" : truthTie[0]);
    var tags = new[] { "Velvet", "Lantern", "Harbor" };
    Require(CollectTell.SameWords(tags, "harbor VELVET lantern") && CollectTell.SameWords(tags, "velvet, lantern, harbor."), "collect tell");
    Require(!CollectTell.SameWords(tags, "velvet lantern") && !CollectTell.SameWords(tags, "velvet lantern harbor extra"), "incomplete collect tell");
    var seated = new GameProgress();
    HostController.AddPlayer(seated, "Nova");
    HostController.AddPlayer(seated, "Bea");
    HostController.AddPlayer(seated, "Rio");
    HostController.SeatWinner(seated);
    Require(seated.Winners.Count == 0, "still playing");
    seated.Players[0].Eliminated = true;
    seated.Players[2].Eliminated = true;
    HostController.SeatWinner(seated);
    Require(seated.Winners.Count == 1 && seated.Winners[0] == "Bea" && seated.Players[0].Name == "Bea" && seated.Players[1].Eliminated && seated.Players[2].Eliminated, "winner on top");
    seated.Players.Single(player => player.Name == "Bea").Eliminated = true;
    HostController.SeatWinner(seated);
    Require(seated.Winners.Count == 0, "everyone sitting");
    Require(UnoTournament.WorldAfter("Nova", "Nova Sephirot") == "Sephirot", "world");

    var progress = new GameProgress();
    Require(UnoTournament.TryRegister(progress, "Nova", "Sephirot", fromTell: true, bracketExists: false) == UnoSignup.Closed, "closed");
    progress.RegistrationOpen = true;
    Require(UnoTournament.TryRegister(progress, "Nova", "Sephirot", fromTell: true, bracketExists: false) == UnoSignup.Added, "first tell");
    Require(UnoTournament.TryRegister(progress, "nova", "sephirot", fromTell: true, bracketExists: false) == UnoSignup.Duplicate, "duplicate");
    Require(UnoTournament.TryRegister(progress, "Nova", "Zalera", fromTell: true, bracketExists: false) == UnoSignup.Added, "same name, other world");
    Require(progress.Players.Count == 2, "two players");

    var json = System.Text.Json.JsonSerializer.Serialize(progress, JsonIo.Options);
    var loaded = System.Text.Json.JsonSerializer.Deserialize<GameProgress>(json, JsonIo.Options);
    Require(loaded is { RegistrationOpen: true } && loaded.Players[0].World == "Sephirot", "reload keeps the roster");
    var older = System.Text.Json.JsonSerializer.Deserialize<GameProgress>("{\"players\":[{\"playerId\":\"ply-1\",\"name\":\"Rio\"}]}", JsonIo.Options);
    Require(older is { RegistrationOpen: false, Players.Count: 1 }, "older progress");
    var party = Read<EventDocument>(Path.Combine(examples, "party.json"));
    Require(Validation.Event(party, true).Ok, "older event file");

    var game = new GameInstance
    {
        InstanceId = "gme-uno",
        Name = "Uno table",
        Formats = [GameFormat.Tournament],
        Tournament = new TournamentBoard(),
    };
    var bracket = new GameProgress();
    foreach (var name in new[] { "Ana", "Bea", "Cal", "Dee", "Eve" })
        HostController.AddPlayer(bracket, name);
    var built = HostController.BuildDuelBracket(game, bracket, new Random(1));
    Require(built is null, built ?? "bracket");
    Require(!bracket.RegistrationOpen, "generating closes registration");
    var board = game.Tournament!;
    Require(board.Matches.Count(match => match.Round == 1) == 4, "first round");
    Require(board.Matches.Count(match => match.Notes == "Bye") == 3, "byes");
    Require(board.Matches.Where(match => match.Notes == "Bye").All(match => HostController.WinnerOf(bracket, match) == match.Players[0]), "bye advances");
    var final = board.Matches.Single(match => match.Round == board.Matches.Max(item => item.Round));
    Require(final.Round == 3, "final");
    var roll = new GameInstance { Name = "Deathroll", Formats = [GameFormat.Tournament] };
    Require(Deathroll.Is(roll) && TellSignup.Word(roll) == "deathroll" && TellSignup.Matches(roll, "deathroll please") && !TellSignup.Matches(roll, "roll"), "deathroll tell");
    var rollProgress = new GameProgress();
    foreach (var name in new[] { "Ana", "Bea", "Cal", "Dee" })
        HostController.AddPlayer(rollProgress, name);
    Require(HostController.BuildDuelBracket(roll, rollProgress, new Random(2)) is null, "deathroll bracket");
    Require(roll.Tournament!.Seats == 2 && roll.Tournament.Matches.Where(match => match.Round == 1).All(match => match.Players.Count == 2), "two per table");
    Require(Deathroll.Announcement("Ana", "the prize").StartsWith("/yell Ana wins Deathroll!", StringComparison.Ordinal), "deathroll shout");

    var playing = board.Matches.Single(match => match.Round == 1 && match.Notes != "Bye");
    var winner = playing.Players[0];
    var other = playing.Players[1];
    HostController.RecordWinner(bracket, board, playing, winner);
    var next = board.Matches.Single(match => match.MatchId == playing.NextMatchId);
    Require(HostController.SeatName(board, next, playing.NextSeat!.Value, bracket) == winner, "advance");
    HostController.RecordWinner(bracket, board, playing, null);
    Require(HostController.SeatName(board, next, playing.NextSeat.Value, bracket) is null, "undo");
    HostController.RecordWinner(bracket, board, playing, other);
    Require(HostController.SeatName(board, next, playing.NextSeat.Value, bracket) == other, "correction");

    var ev = new EventDocument
    {
        EventId = "evt-uno",
        Games = [game],
        Prizes =
        [
            new PrizeEntry
            {
                PrizeId = "prz-uno",
                GameInstanceId = game.InstanceId,
                RewardType = RewardType.AC,
                Amount = 2000,
            },
        ],
    };
    bracket.Winners.Clear();
    bracket.Winners.Add(other);
    var state = new LiveEventState { EventId = ev.EventId };
    UnoTournament.LinkChampion(ev, game, bracket, state);
    Require(state.Prizes["prz-uno"].Status == AwardStatus.Pending && state.Prizes["prz-uno"].Winners[0] == other, "prize is pending");
    var line = UnoTournament.Announcement(other, UnoTournament.PrizeLabel(ev, game));
    Require(line.StartsWith("/yell ", StringComparison.Ordinal) && line.Contains(other, StringComparison.Ordinal) && line.Contains("2,000 AC", StringComparison.Ordinal), line);
});

Check("trivia scores", () =>
{
    var game = new GameInstance
    {
        InstanceId = "gme-trivia",
        Name = "Hall trivia",
        Category = "Trivia",
        Formats = [GameFormat.QuestionAnswer],
        Rounds =
        [
            new GameRound { RoundId = "q1", Prompt = "One", CorrectAnswer = "A" },
            new GameRound { RoundId = "q2", Prompt = "Two", CorrectAnswer = "B" },
            new GameRound { RoundId = "q3", Prompt = "Three", CorrectAnswer = "C" },
        ],
    };
    var progress = new GameProgress();
    var nova = TriviaScore.Ensure(progress, "Nova", "Sephirot");
    var otherNova = TriviaScore.Ensure(progress, "Nova", "Zalera");
    Require(nova.PlayerId != otherNova.PlayerId, "same name, different world");
    Require(TriviaScore.Ensure(progress, "nova", "sephirot").PlayerId == nova.PlayerId, "duplicate player");
    TriviaScore.Hear(progress, "Rio", "Sephirot", "A", "q1");
    Require(progress.Players.All(player => player.Name != "Rio"), "room chat does not join the roster");
    TriviaScore.Hear(progress, "Nova", "Sephirot", "A", "q1");
    Require(progress.Trivia?.Heard.Any(item => item.Name == "Nova") == true, "a registered tell is heard");
    Require(TriviaScore.Award(progress, "q1", nova.PlayerId) is null, "first point");
    Require(TriviaScore.Award(progress, "q1", otherNova.PlayerId) is not null, "second answer gets no point");
    Require(TriviaScore.Award(progress, "q2", nova.PlayerId) is null, "another question");
    Require(TriviaScore.Points(progress.Trivia, nova.PlayerId) == 2, "two points");
    var announced = TriviaScore.PointYell(game, progress, TriviaScore.Questions(game, progress.Trivia)[0]);
    Require(announced.Count == 1 && announced[0] == "/yell Question 1 goes to Nova (Sephirot)! That's 2 points.", announced[0]);
    Require(TriviaScore.PointYell(game, new GameProgress(), new TriviaQuestion("q1", "", "One", "A", false)).Count == 0, "no point yet");
    Require(TriviaScore.Skip(progress, "q3") is null, "skip");
    Require(TriviaScore.Points(progress.Trivia, nova.PlayerId) == 2, "skip adds nothing");
    Require(TriviaScore.Restore(progress, "q3") is null, "restore");
    Require(TriviaScore.Award(progress, "q3", otherNova.PlayerId) is null, "restored question");
    var rows = TriviaScore.Board(progress);
    Require(rows.Single(row => row.PlayerId == nova.PlayerId).Rank == 1, "leader");
    Require(rows.Single(row => row.PlayerId == otherNova.PlayerId).Rank == 2, "second");

    Require(TriviaScore.Reassign(progress, "q3", nova.PlayerId) is null, "reassign");
    Require(TriviaScore.Points(progress.Trivia, otherNova.PlayerId) == 0, "old player lost the point");
    Require(TriviaScore.Undo(progress) is null, "undo reassign");
    Require(TriviaScore.Points(progress.Trivia, otherNova.PlayerId) == 1, "point restored");

    var tied = TriviaScore.Ensure(progress, "Bea", "Sephirot");
    Require(TriviaScore.Award(progress, "q2", tied.PlayerId) is not null, "q2 already scored");
    progress.Trivia!.Results.RemoveAll(result => result.QuestionId == "q2");
    Require(TriviaScore.Award(progress, "q2", tied.PlayerId) is null, "bea scores q2");
    var tiedRows = TriviaScore.Board(progress);
    var novaRank = tiedRows.Single(row => row.PlayerId == nova.PlayerId).Rank;
    var beaRank = tiedRows.Single(row => row.PlayerId == tied.PlayerId).Rank;
    Require(novaRank == beaRank, "equal scores share a rank");

    var ev = new EventDocument
    {
        EventId = "evt-trivia",
        Games = [game],
        Prizes = [new PrizeEntry { PrizeId = "prz-trivia", GameInstanceId = game.InstanceId, RewardType = RewardType.AC, Amount = 1250 }],
    };
    var state = new LiveEventState { EventId = ev.EventId };
    var filedGame = new GameInstance
    {
        Rounds =
        [
            new GameRound { RoundId = "q1", Prompt = "One" },
            new GameRound
            {
                RoundId = "tb",
                Title = "Aetherphone Trivia — Tiebreaker (ONLY if tied)",
                Prompt = "What tracks hunt marks?",
                CorrectAnswer = "Hunts",
                Extras = new Dictionary<string, string> { ["roundType"] = "TIEBREAKER", ["includeInRegularQuestionCount"] = "false" },
            },
        ],
    };
    var filed = TriviaScore.Questions(filedGame, null);
    Require(filed.Count == 2 && !filed[0].Extra && filed[1].Extra && filed[1].Id == "tb" && filed[1].Answer == "Hunts", "the file's tiebreaker stays out of the regular count");
    Require(TriviaScore.Progress(filedGame, new GameProgress()).Left == 1, "one regular question");
    Require(TriviaScore.Heading(filedGame, new GameProgress()) == "Question 1 of 1", TriviaScore.Heading(filedGame, new GameProgress()));
    var filedProgress = new GameProgress();
    Require(TriviaScore.OpenTiebreak(filedGame, filedProgress), "open the filed tiebreaker");
    Require(TriviaScore.Current(filedGame, filedProgress) is { Extra: true, Id: "tb" }, "tiebreaker is current");
    Require(TriviaScore.Finish(ev, game, progress, state) is not null, "tie needs a tiebreaker");
    TriviaScore.AddTiebreak(game, progress, "One more", "Yes");
    var extra = TriviaScore.Current(game, progress);
    if (extra is not { Extra: true } tiebreak)
        throw new InvalidOperationException("tiebreaker is current");
    Require(TriviaScore.Award(progress, tiebreak.Id, nova.PlayerId) is null, "tiebreaker point");
    Require(TriviaScore.Finish(ev, game, progress, state) is null, "single winner");
    Require(state.Prizes["prz-trivia"].Status == AwardStatus.Pending, "prize pending");
    Require(progress.Winners[0] == "Nova (Sephirot)", progress.Winners[0]);
    var champion = TriviaScore.ChampionYell(progress.Winners[0], TriviaScore.Points(progress.Trivia, nova.PlayerId), TriviaScore.PrizeLabel(ev, game));
    var asked = new GameInstance
    {
        Rounds = [new GameRound { RoundId = "q", Prompt = "What color is the accent?", Choices = ["Gold", "Mint"], CorrectAnswer = "classified" }],
    };
    var copied = TriviaScore.QuestionYell(asked, new GameProgress(), TriviaScore.Questions(asked, null)[0]);
    Require(copied.Count == 1 && copied[0] == "/yell Question 1: What color is the accent? Gold / Mint", copied[0]);
    var pasted = "Question 1: What color is the accent? Gold / Mint";
    Require(TriviaScore.IsQuestion(asked, new GameProgress(), TriviaScore.Questions(asked, null)[0], pasted), "a pasted question is recognized");
    Require(TriviaScore.IsQuestion(asked, new GameProgress(), TriviaScore.Questions(asked, null)[0], "What color is the accent?"), "a yelled question is recognized");
    Require(!TriviaScore.IsQuestion(asked, new GameProgress(), TriviaScore.Questions(asked, null)[0], "Gold"), "a short answer is not the question");
    var fresh = new GameProgress();
    Require(TriviaScore.Begin(fresh, "q", new DateTimeOffset(2026, 11, 14, 15, 0, 0, TimeSpan.Zero)), "pasting starts the timer");
    Require(!TriviaScore.Begin(fresh, "q", new DateTimeOffset(2026, 11, 14, 15, 0, 10, TimeSpan.Zero)), "the second line does not restart it");
    Require(!copied[0].Contains("classified", StringComparison.Ordinal), "answer stays off the question");
    var longPrompt = new string('a', 40) + " marigold";
    var longGame = new GameInstance { Rounds = [new GameRound { RoundId = "long", Prompt = string.Join(". ", Enumerable.Repeat(longPrompt, 20)) }] };
    var parts = TriviaScore.QuestionYell(longGame, new GameProgress(), TriviaScore.Questions(longGame, null)[0]);
    Require(parts.Count > 1 && parts.All(line => line.StartsWith("/yell ", StringComparison.Ordinal) && line.Length <= TriviaScore.YellLimit), "long question splits");
    Require(string.Join(" ", parts).Contains("marigold", StringComparison.Ordinal), "question words stay");
    Require(champion.StartsWith("/yell And we have our trivia champion!", StringComparison.Ordinal), champion);
    Require(champion.Contains("Nova (Sephirot)", StringComparison.Ordinal) && champion.Contains("1,250 AC", StringComparison.Ordinal), champion);

    var top = TriviaScore.TopThree(TriviaScore.Board(progress), 4, 0);
    Require(top.Count > 0 && top[0].StartsWith("/yell ", StringComparison.Ordinal), "top three yell");
    Require(top.All(line => line.Contains("Nova (Sephirot)", StringComparison.Ordinal) || top.Any(item => item.Contains("Nova (Sephirot)", StringComparison.Ordinal))), "names kept");
    var many = new GameProgress();
    for (var index = 0; index < 30; index++)
    {
        var player = TriviaScore.Ensure(many, "Player Name Number " + index.ToString("00"), "Sephirot");
        if (index % 2 == 0)
            TriviaScore.Adjust(many, player.PlayerId, index);
    }

    var packed = TriviaScore.AllScores(TriviaScore.Board(many));
    Require(packed.Count > 1, "long board splits");
    Require(packed.All(line => line.StartsWith("/yell ", StringComparison.Ordinal)), "each part is a yell");
    Require(packed.All(line => line.Length <= TriviaScore.YellLimit), "each yell fits");
    var combined = string.Join("\n", packed);
    Require(combined.Contains("Player Name Number 00", StringComparison.Ordinal) && combined.Contains("Player Name Number 29", StringComparison.Ordinal), "no name dropped");

    var json = System.Text.Json.JsonSerializer.Serialize(progress, JsonIo.Options);
    var loaded = System.Text.Json.JsonSerializer.Deserialize<GameProgress>(json, JsonIo.Options);
    Require(loaded?.Trivia is { Ended: true } && TriviaScore.Points(loaded.Trivia, nova.PlayerId) == TriviaScore.Points(progress.Trivia, nova.PlayerId), "reload keeps scores");
    var older = System.Text.Json.JsonSerializer.Deserialize<GameProgress>("{}", JsonIo.Options);
    Require(older?.Trivia is null, "older progress");
    var party = Read<EventDocument>(Path.Combine(examples, "party.json"));
    Require(Validation.Event(party, true).Ok, "older event");
    TriviaScore.Move(game, progress, -1);
    TriviaScore.Move(game, progress, 1);
    Require(TriviaScore.Current(game, progress) is not null, "navigation");

    var start = new DateTimeOffset(2026, 11, 13, 18, 0, 0, TimeSpan.Zero);
    var timed = new GameProgress();
    Require(TriviaScore.Arm(timed, "q1", start, false), "timer starts");
    Require(!TriviaScore.Arm(timed, "q1", start.AddSeconds(10), false), "timer keeps running");
    var running = TriviaScore.ReadClock(timed, "q1", start.AddSeconds(10));
    Require(running.Label == "0:50" && !running.Final && !running.Done, running.Label);
    var fiveLeft = TriviaScore.ReadClock(timed, "q1", start.AddSeconds(55));
    Require(!fiveLeft.Final && fiveLeft.Label == "0:05", fiveLeft.Label);
    var ending = TriviaScore.ReadClock(timed, "q1", start.AddSeconds(57));
    Require(ending.Final && ending.Label == "3", ending.Label);
    var lastSecond = TriviaScore.ReadClock(timed, "q1", start.AddSeconds(59.1));
    Require(lastSecond.Final && lastSecond.Label == "1", lastSecond.Label);
    var finished = TriviaScore.ReadClock(timed, "q1", start.AddSeconds(60));
    Require(finished.Done && finished.Label == "Time", finished.Label);
    var waiting = TriviaScore.ReadClock(new GameProgress(), "q0", start);
    Require(waiting.Label == "1:00" && !waiting.Final && !waiting.Done, "timer waits until it is started");
    Require(TriviaScore.Arm(timed, "q2", start.AddMinutes(1), false), "next question");
    Require(TriviaScore.ReadClock(timed, "q2", start.AddMinutes(1)).Label == "1:00", "fresh minute");
    Require(TriviaScore.CountdownYell(60) is null && TriviaScore.CountdownYell(9) is null && TriviaScore.CountdownYell(8) is null && TriviaScore.CountdownYell(3) is null && TriviaScore.CountdownYell(1) is null && TriviaScore.CountdownYell(0) is null, "quiet seconds stay quiet");
    Require(TriviaScore.CountdownYell(15) == "/yell Last call!", "last call at 15");
    Require(TriviaScore.CountdownYell(10) == "/yell 3!" && TriviaScore.CountdownYell(6) == "/yell 2!" && TriviaScore.CountdownYell(2) == "/yell 1!", "countdown is spaced out");
    Require(TriviaScore.IsCountdown("3!") && TriviaScore.IsCountdown("Last call!") && !TriviaScore.IsCountdown("Chirper"), "countdown lines are not answers");
    var lastCall = TriviaScore.DueYells(15, -1);
    Require(lastCall.Lines.Count == 1 && lastCall.Lines[0] == "/yell Last call!" && lastCall.Announced == 15, "last call yells once");
    Require(TriviaScore.DueYells(14, lastCall.Announced).Lines.Count == 0, "last call does not repeat");
    var holding = TriviaScore.DueYells(11, -1);
    Require(holding.Lines.Count == 0 && holding.Announced == -1, "eleven does not yell");
    var three = TriviaScore.DueYells(10, holding.Announced);
    Require(three.Lines.Count == 1 && three.Lines[0] == "/yell 3!" && three.Announced == 10, three.Lines.Count == 0 ? "missing three" : three.Lines[0]);
    var stillThree = TriviaScore.DueYells(9, three.Announced);
    Require(stillThree.Lines.Count == 0 && stillThree.Announced == 10, "three does not repeat");
    var quiet = TriviaScore.DueYells(7, stillThree.Announced);
    Require(quiet.Lines.Count == 0 && quiet.Announced == 10, "seven does not yell");
    var two = TriviaScore.DueYells(6, quiet.Announced);
    Require(two.Lines.Count == 1 && two.Lines[0] == "/yell 2!", "two");
    var one = TriviaScore.DueYells(2, two.Announced);
    Require(one.Lines.Count == 1 && one.Lines[0] == "/yell 1!" && one.Announced == 2, "one");
    Require(TriviaScore.DueYells(1, one.Announced).Lines.Count == 0, "one does not repeat");
    var jumped = TriviaScore.DueYells(10, -1);
    Require(jumped.Lines.Count == 1 && jumped.Lines[0] == "/yell 3!" && jumped.Announced == 10, "opening during the countdown yells that second only");
    Require(TriviaScore.DueYells(0, 2).Lines.Count == 0, "time stays on screen");
});

Check("due cue", () =>
{
    var ev = new EventDocument
    {
        EventId = "evt-cue",
        EventName = "Cue",
        Date = "2026-11-12",
        Timezone = "UTC",
        Schedule =
        [
            new ScheduleActivity { ActivityId = "act-dj", StartTime = "20:00", EndTime = "20:10", Category = ActivityCategory.DjSet, Title = "Set" },
            new ScheduleActivity { ActivityId = "act-game", StartTime = "20:10", EndTime = "20:20", Category = ActivityCategory.Game, Title = "Uno" },
        ],
    };
    var state = new LiveEventState { CurrentActivityId = "act-dj" };
    var before = new DateTimeOffset(2026, 11, 12, 20, 9, 0, TimeSpan.Zero);
    var after = new DateTimeOffset(2026, 11, 12, 20, 10, 0, TimeSpan.Zero);
    Require(ScheduleOrder.DueCue(ev, state, before) is null, "the game is not due yet");
    Require(ScheduleOrder.DueCue(ev, state, after)?.ActivityId == "act-game", "the party game is due");
    state.CurrentActivityId = "act-game";
    Require(ScheduleOrder.DueCue(ev, state, after) is null, "the current game should stay quiet");
});

Check("yell prompts", () =>
{
    var one = ChatLines.Yells("/yell Welcome in, everyone.");
    Require(one.Count == 1 && one[0] == "/yell Welcome in, everyone.", "a saved yell stays a yell");
    Require(!one[0].EndsWith('1'), "the copy has no number");
    var old = ChatLines.Yells("/sh Welcome in, everyone.");
    Require(old.Count == 1 && old[0] == "/yell Welcome in, everyone.", "an old shout copies as a yell");

    var gathered = ChatLines.Yells("/yell We /gather/ as a community.");
    Require(gathered.Count == 1 && gathered[0].Contains("/gather/", StringComparison.Ordinal), "/gather/ stays inside the yell");

    var three = ChatLines.Yells("/yell First line.\n/sh Second line.\n/sh Third line.");
    Require(three.Count == 3 && three[0] == "/yell First line." && three[2] == "/yell Third line.", "each yell is its own prompt");

    var scripts = new List<ScriptDocument>
    {
        new() { ScriptId = "scr-send", Announcement = "/yell First." },
        new() { ScriptId = "scr-send-chat-2", Announcement = "/yell Second." },
        new() { ScriptId = "scr-send-chat-10", Announcement = "/yell Tenth." },
        new() { ScriptId = "scr-send-cues", Announcement = "/yell Cue." },
        new() { ScriptId = "scr-send-cues-chat-2", Announcement = "/yell Cue two." },
    };
    var section = ChatLines.Section(scripts, "scr-send");
    Require(section.Count == 3 && section[0] == "/yell First." && section[1] == "/yell Second." && section[2] == "/yell Tenth.", "the section follows its own yells");
    var cues = ChatLines.Section(scripts, "scr-send-cues-chat-2");
    Require(cues.Count == 2 && cues[0] == "/yell Cue." && cues[1] == "/yell Cue two.", "a later yell still belongs to its section");
});

Check("venue teleport", () =>
{
    var house = new VenueInfo { World = "Sephirot", Ward = "24", Plot = "32", Notes = "Mist | Ward 24 | Plot 32." };
    Require(VenueAddress.TryCommand(house, out var command, out _, out var error), error);
    Require(command == "Sephirot mist 24 32", command);

    var beds = new VenueInfo { World = "Jenova", District = "Lavender Beds", Ward = "Ward 3", Plot = "plot 10" };
    Require(VenueAddress.TryCommand(beds, out var bedsCommand, out _, out _), "lavender beds");
    Require(bedsCommand == "Jenova lavender 3 10", bedsCommand);

    var hall = new VenueInfo { World = "Jenova", Name = "The Sample Hall", Notes = "A made-up room." };
    Require(!VenueAddress.TryCommand(hall, out _, out _, out var missing), "a room without a plot should not teleport");
    Require(!string.IsNullOrWhiteSpace(missing), "the reason is explained");
});

Check("sync code", () =>
{
    Require(PlannerSync.TryReadCode("ab3-k7m", out var code, out var host, out var port, out _), "a short code");
    Require(code == "AB3K7M" && host is null && port == 0, code);
    Require(PlannerSync.TryReadCode("AB3K7M@10.0.0.8:47821", out var remote, out var remoteHost, out var remotePort, out _), "an address code");
    Require(remote == "AB3K7M" && remoteHost == "10.0.0.8" && remotePort == 47821, remoteHost + ":" + remotePort);
    Require(!PlannerSync.TryReadCode("nope", out _, out _, out _, out var error), "a bad code is refused");
    Require(error.Length > 0, "the reason is explained");
    var broadcast = PlannerSync.SubnetBroadcast(IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0"));
    Require(broadcast?.ToString() == "192.168.1.255", "a home network broadcasts to the whole subnet");
    Require(PlannerSync.TryReadBeacon("EH1 AB3K7M 47821", "ab3k7m", out var beacon) && beacon == 47821, "a beacon carries the code and port");
    Require(!PlannerSync.TryReadBeacon("EH1? AB3K7M", "AB3K7M", out _), "a search is not a beacon");
});

Check("sample script", () =>
{
    var script = Read<ScriptDocument>(Path.Combine(examples, "script-welcome.json"));
    var report = Validation.Script(script, true);
    Require(report.Ok, string.Join(" ", report.Errors));
});

Check("daylight saving", () =>
{
    var summer = EventClock.Read("2026-07-15", "12:00", "America/New_York");
    Require(summer.Ok && summer.Instant.Offset == TimeSpan.FromHours(-4), "July offset " + summer.Instant.Offset);
    var winter = EventClock.Read("2026-12-05", "20:00", "America/New_York");
    Require(winter.Ok && winter.Instant.Offset == TimeSpan.FromHours(-5), "December offset " + winter.Instant.Offset);
    var gap = EventClock.Read("2026-03-08", "02:30", "America/New_York");
    Require(gap.Ok && !string.IsNullOrWhiteSpace(gap.Note), "spring gap should be reported");
});

Check("loose enums", () =>
{
    var ev = JsonIo.ReadText<EventDocument>("""
        { "schemaVersion": 1, "eventId": "evt-enum", "eventName": "Enum", "date": "2026-01-02",
          "schedule": [ { "activityId": "act-1", "title": "Set", "category": "DJ Set" } ] }
        """);
    Require(ev!.Schedule[0].Category == ActivityCategory.DjSet, "DJ Set");
    var coins = JsonIo.ReadText<EventDocument>("""
        { "schemaVersion": 1, "eventId": "evt-ac", "eventName": "AC", "date": "2026-01-02",
          "prizes": [ { "prizeId": "prz-1", "rewardType": "AC", "amount": 1250 } ] }
        """);
    var older = JsonIo.ReadText<EventDocument>("""
        { "schemaVersion": 1, "eventId": "evt-old", "eventName": "Old", "date": "2026-01-02",
          "prizes": [ { "prizeId": "prz-1", "rewardType": "AetherCoins", "amount": 1250 } ] }
        """);
    Require(coins!.Prizes[0].RewardType == RewardType.AC && older!.Prizes[0].RewardType == RewardType.AC, "AC is the reward, and the old name still opens");
    Require(Labels.Reward(coins.Prizes[0]) == "1250 AC", Labels.Reward(coins.Prizes[0]));
});

Check("answers stay hidden", () =>
{
    var progress = new GameProgress();
    Require(!HostController.IsRevealed(progress, "rnd-1"), "starts hidden");
    HostController.Reveal(progress, "rnd-1");
    Require(HostController.IsRevealed(progress, "rnd-1"), "reveal");
    HostController.Hide(progress, "rnd-1");
    Require(!HostController.IsRevealed(progress, "rnd-1"), "hide");
});

Check("manual progression", () =>
{
    var ev = Read<EventDocument>(Path.Combine(examples, "event-starlight.json"));
    var state = new LiveEventState { EventId = ev.EventId };
    var before = state.CurrentActivityId;
    _ = ScheduleOrder.Suggested(ev, state, EventClock.Read(ev.Date, "20:30", ev.Timezone).Instant);
    Require(state.CurrentActivityId == before, "the clock must not move the host");
    HostController.Start(ev, state);
    Require(state.CurrentActivityId == "act-welcome", "start at welcome");
    HostController.Advance(ev, state);
    Require(ScheduleOrder.StatusOf(ev.Schedule[0], state) == ActivityProgressStatus.Completed, "welcome completed");
    Require(state.CurrentActivityId == "act-nova", "next is the DJ");
});

Check("full script", () =>
{
    var scripts = new List<ScriptDocument>
    {
        new()
        {
            ScriptId = "scr-open",
            SpokenText = string.Join("\n\n", Enumerable.Range(1, 8).Select(number => "Paragraph " + number + " of the opening.")),
            Announcement = "/yell Paragraph 1 of the opening.",
        },
    };
    for (var number = 2; number <= 8; number++)
    {
        scripts.Add(new ScriptDocument
        {
            ScriptId = "scr-open-chat-" + number,
            SpokenText = "Paragraph " + number + " of the opening.",
            Announcement = "/yell Paragraph " + number + " of the opening.",
        });
    }

    var opening = ScriptSpeech.Paragraphs(scripts, "scr-open-chat-5");
    Require(opening.Count == 8, "eight paragraphs from the middle of the speech");
    Require(opening.All(paragraph => paragraph.Yell.StartsWith("/yell ", StringComparison.Ordinal) && paragraph.Parts.Count >= 1), "every paragraph has a yell");
    Require(!ScriptSpeech.SpokenScript(opening).Contains("/yell", StringComparison.Ordinal), "the spoken script has no yell prefix");
    Require(opening[7].Spoken.Contains("Paragraph 8", StringComparison.Ordinal), "the last paragraph is kept");

    var many = Enumerable.Range(1, 20).Select(number => new ScriptDocument
    {
        ScriptId = number == 1 ? "scr-long" : "scr-long-chat-" + number,
        SpokenText = "Line " + number + ".",
        Announcement = "/yell Line " + number + ".",
    }).ToList();
    Require(ScriptSpeech.Paragraphs(many, "scr-long").Count == 20, "twenty paragraphs");
    Require(ScriptSpeech.Paragraphs(many, "scr-long-chat-20").Count == 20, "the last continuation still shows all twenty");

    var one = ScriptSpeech.Paragraphs([new ScriptDocument { ScriptId = "scr-one", SpokenText = "Hello there.", Announcement = "Hello there." }], "scr-one");
    Require(one.Count == 1 && one[0].Yell == "/yell Hello there.", one[0].Yell);

    var body = string.Join(" ", Enumerable.Range(0, 40).Select(number => "Sentence " + number + " stays intact."));
    var fitted = ScriptSpeech.Fit("/yell " + body);
    Require(fitted.Count > 1 && fitted.All(line => line.StartsWith("/yell ", StringComparison.Ordinal) && line.Length <= ChatLines.YellLimit), "a long yell splits inside the chat limit");
    Require(string.Join(" ", fitted.Select(line => line["/yell ".Length..])) == body, "splitting does not drop words");

    var ev = new EventDocument
    {
        EventId = "evt-speech",
        Date = "2026-11-14",
        Timezone = "America/New_York",
        Scripts = scripts,
        Schedule =
        [
            new ScheduleActivity { ActivityId = "act-open", ScriptId = "scr-open", StartTime = "15:00", EndTime = "15:05", Title = "Opening" },
            new ScheduleActivity { ActivityId = "act-open-2", ScriptId = "scr-open-chat-2", StartTime = "15:00", EndTime = "15:00", Title = "Opening continued" },
            new ScheduleActivity { ActivityId = "act-open-8", ScriptId = "scr-open-chat-8", StartTime = "15:00", EndTime = "15:00", Title = "Opening continued 8" },
            new ScheduleActivity { ActivityId = "act-dj", ScriptId = "scr-dj", StartTime = "15:05", EndTime = "16:00", Title = "DJ" },
        ],
    };
    ev.Scripts.Add(new ScriptDocument { ScriptId = "scr-dj", SpokenText = "Here is the DJ.", Announcement = "/yell Here is the DJ." });
    var state = new LiveEventState { CurrentActivityId = "act-open" };
    HostController.Advance(ev, state);
    Require(ScheduleOrder.Spoken(ev).Count == 2 && ScheduleOrder.Spoken(ev)[0].ActivityId == "act-open", "the schedule keeps the speech, not each copied paragraph");
    Require(state.CurrentActivityId == "act-dj", "next activity leaves the whole speech");
    Require(ScheduleOrder.StatusOf(ev.Schedule.First(item => item.ActivityId == "act-open-8"), state) == ActivityProgressStatus.Completed, "continuation slots finish with the speech");
    var cursor = new SpeechCursor { Index = 2, Copied = [0, 1] };
    state.Speeches["scr-open"] = cursor;
    var saved = System.Text.Json.JsonSerializer.Serialize(state, JsonIo.Options);
    var loaded = System.Text.Json.JsonSerializer.Deserialize<LiveEventState>(saved, JsonIo.Options);
    Require(loaded!.Speeches["scr-open"].Index == 2 && loaded.Speeches["scr-open"].Copied.Count == 2, "progress survives a reload");

    var partyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "pluginConfigs", "EventHorizon", "Events", "evt-aetherphone-gathering-2026-11-14.json");
    if (!File.Exists(partyPath))
        return;
    var party = JsonIo.Read<EventDocument>(partyPath)!;
    var welcome = ScriptSpeech.Paragraphs(party.Scripts, "scr-welcome");
    Require(welcome.Count == 8, "the 3:00 opening shows " + welcome.Count + " paragraphs");
    Require(welcome[0].Yell.Contains("three o'clock", StringComparison.Ordinal), welcome[0].Yell);
    Require(welcome[7].Spoken.Contains("fantastic afternoon", StringComparison.Ordinal), welcome[7].Spoken);
    Require(ScriptSpeech.Paragraphs(party.Scripts, "scr-welcome-chat-8").Count == 8, "opening continuation shows all eight");
    Require(welcome.All(paragraph => paragraph.Yell.StartsWith("/yell ", StringComparison.Ordinal)), "opening yells");
    Require(!ScriptSpeech.SpokenScript(welcome).Contains("/yell", StringComparison.Ordinal), "opening spoken text stays readable");
    var close = ScriptSpeech.Paragraphs(party.Scripts, "scr-close");
    Require(close.Count >= 8, "the closing speech shows " + close.Count + " paragraphs");
    var exported = System.Text.Json.JsonSerializer.Serialize(party, JsonIo.Options);
    var imported = System.Text.Json.JsonSerializer.Deserialize<EventDocument>(exported, JsonIo.Options)!;
    Require(imported.Scripts.Count == party.Scripts.Count && imported.Schedule.Count == party.Schedule.Count, "export keeps every script and activity");
    Require(ScriptSpeech.Paragraphs(imported.Scripts, "scr-welcome").Count == 8, "reimport keeps the opening");
    Require(imported.Games.Count == party.Games.Count && imported.Prizes.Count == party.Prizes.Count && imported.Djs.Count == party.Djs.Count, "games, prizes, and DJs stay");
});

Check("edit wrap", () =>
{
    static float Width(string value) => value.Length;
    static string Shown(string value, IReadOnlyList<TextLine> lines) =>
        string.Join("|", lines.Select(line => value[line.Start..line.End]));

    var wrapped = WrappedBox.Layout("hello world", 5, Width);
    Require(Shown("hello world", wrapped) == "hello|world", Shown("hello world", wrapped));
    var kept = WrappedBox.Layout("one\ntwo", 80, Width);
    Require(kept.Count == 2 && kept[0].Hard && kept[0].End == 3 && kept[1].Start == 4, "a typed line break stays");
    var word = WrappedBox.Layout("abcdef", 3, Width);
    Require(Shown("abcdef", word) == "abc|def", Shown("abcdef", word));
    var blank = WrappedBox.Layout("a\n\nb", 80, Width);
    Require(blank.Count == 3 && blank[1].Start == blank[1].End, "an empty line stays");
});

Check("live sync", () =>
{
    var local = new LiveEventState();
    var remote = new LiveEventState();
    var mine = new GameProgress { RegistrationOpen = true };
    mine.Players.Add(new PlayerRecord { PlayerId = "ply-nova", Name = "Nova", World = "Sephirot", Eliminated = true, Score = 2 });
    local.Games["gme-truths"] = mine;
    var theirs = new GameProgress { RegistrationOpen = true };
    theirs.Players.Add(new PlayerRecord { PlayerId = "ply-bea", Name = "Bea", World = "Mateus", Score = 1 });
    remote.Games["gme-truths"] = theirs;
    var merged = LiveMerge.Apply(local, remote, remoteNewer: true);
    var players = merged.Games["gme-truths"].Players;
    Require(players.Any(player => player.Name == "Nova" && player.Eliminated && player.Score == 2), "a local registration survives a newer snapshot");
    Require(players.Any(player => player.Name == "Bea" && player.Score == 1), "the other planner's player arrives");
    Require(LiveMerge.Differs(merged, remote), "the combined roster is sent back");
    var older = LiveMerge.Apply(local, remote, remoteNewer: false);
    Require(older.Games["gme-truths"].Players.Count == 1 && older.Games["gme-truths"].Players[0].Name == "Nova", "an older snapshot does not wipe the roster");
});

Check("send winner", () =>
{
    var ev = new EventDocument
    {
        EventId = "evt-send",
        EventName = "Party",
        Date = "2026-11-14",
        Prizes = [new PrizeEntry { PrizeId = "prz-send", RewardType = RewardType.AC, Amount = 1250 }],
    };
    var game = new GameInstance { InstanceId = "gme-send", Name = "Send or Delete", PrizeId = "prz-send" };
    var progress = new GameProgress();
    progress.Players.Add(new PlayerRecord { PlayerId = "ply-1", Name = "Nova", World = "Sephirot", Eliminated = true });
    progress.Players.Add(new PlayerRecord { PlayerId = "ply-2", Name = "Bea", World = "Mateus" });
    var yell = SendOrDelete.Yell(ev, game, progress);
    Require(yell.StartsWith("/yell ", StringComparison.Ordinal) && yell.Contains("Bea (Mateus)") && yell.Contains("1,250 AC") && !yell.Contains("[WINNER]"), yell);
    progress.Players[1].Eliminated = true;
    Require(SendOrDelete.Yell(ev, game, progress).Length == 0, "nobody left standing");
    var round = new GameRound
    {
        FeaturedStaff = "TBD - assign staff member and collect response",
        Choices = ["SEND", "DELETE"],
        Extras = new Dictionary<string, string> { ["chirp"] = "I have a separate Discord account." },
    };
    Require(SendOrDelete.ChirpYell(round) == "/yell I have a separate Discord account.", SendOrDelete.ChirpYell(round));
    Require(SendOrDelete.QuestionYell == "/yell Would they send or delete this chirp?", "question");
    Require(!SendOrDelete.ChirpYell(round).Contains("Would they", StringComparison.Ordinal), "the chirp stays separate from the question");
    round.CorrectAnswer = "DELETE";
    Require(SendOrDelete.ChoseYell(round) == "/yell They chose... DELETE!", SendOrDelete.ChoseYell(round));
    round.FeaturedStaff = "Alliyah";
    Require(SendOrDelete.ChoseYell(round) == "/yell Alliyah chose... DELETE!", SendOrDelete.ChoseYell(round));
});

Check("show djs", () =>
{
    var ev = new EventDocument
    {
        Date = "2026-11-14",
        Timezone = "America/New_York",
        Djs =
        [
            new DjSlot { DjId = "dj-a", Name = "Aura", StartTime = "11:00", EndTime = "13:00" },
            new DjSlot { DjId = "dj-f", Name = "Frosty", StartTime = "13:00", EndTime = "15:00" },
            new DjSlot { DjId = "dj-y", Name = "Yannick", StartTime = "15:00", EndTime = "18:00" },
        ],
    };
    var morning = EventClock.Read(ev.Date, "07:00", ev.Timezone);
    Require(morning.Ok, morning.Note ?? "morning");
    var before = HostController.OnStage(ev, null, morning.Instant);
    Require(before.Current is null && before.Upcoming?.Name == "Aura", "before the show");
    var checkin = HostController.OnStage(ev, new ScheduleActivity { ActivityId = "act-checkin", StartTime = "12:00" }, morning.Instant);
    Require(checkin.Current?.Name == "Aura" && checkin.Upcoming?.Name == "Frosty", "the activity moves the current DJ");
    var handoff = HostController.OnStage(ev, new ScheduleActivity { ActivityId = "act-dj-frosty", StartTime = "13:00" }, morning.Instant);
    Require(handoff.Current?.Name == "Frosty" && handoff.Upcoming?.Name == "Yannick", "the next set takes over");
});


var temp = Path.Combine(Path.GetTempPath(), "event-horizon-verify-" + Guid.NewGuid().ToString("N"));
failed += StoreTests(temp);

if (failed > 0)
{
    Console.Error.WriteLine(failed + " check(s) failed.");
    return 1;
}

Console.WriteLine("Event Horizon checks passed.");
return 0;

int StoreTests(string directory)
{
    var local = 0;
    var store = new HorizonStore(directory, new QuietLog());
    store.LoadAll();
    try
    {
        var threw = false;
        try
        {
            store.ImportEvent("{", ImportChoice.Ask);
        }
        catch (System.Text.Json.JsonException)
        {
            threw = true;
        }

        if (!threw)
        {
            Console.Error.WriteLine("FAIL malformed json was accepted");
            local++;
        }

        var created = store.CreateEvent();
        var rejected = store.ImportEvent("""
            { "schemaVersion": 2, "eventId": "evt-future", "eventName": "Future", "date": "2026-12-05" }
            """, ImportChoice.Ask);
        if (rejected.Success || rejected.Report.Errors.Count == 0)
        {
            Console.Error.WriteLine("FAIL schema 2 was accepted");
            local++;
        }

        if (store.Events.ContainsKey("evt-future"))
        {
            Console.Error.WriteLine("FAIL schema 2 was written");
            local++;
        }

        var same = JsonIo.Clone(created);
        same.SchemaVersion = 1;
        var ask = store.ImportEvent(System.Text.Json.JsonSerializer.Serialize(same, JsonIo.Options), ImportChoice.Ask);
        if (!ask.NeedsChoice || store.Events[created.EventId].EventName != "New event")
        {
            Console.Error.WriteLine("FAIL conflict replaced without a choice");
            local++;
        }

        same.EventName = "Replaced";
        var replaced = store.ImportEvent(System.Text.Json.JsonSerializer.Serialize(same, JsonIo.Options), ImportChoice.Replace);
        if (!replaced.Success || store.Events[created.EventId].EventName != "Replaced")
        {
            Console.Error.WriteLine("FAIL replace did not keep the id");
            local++;
        }

        if (Directory.GetFiles(store.BackupDir, "*.json").Length == 0)
        {
            Console.Error.WriteLine("FAIL replace did not keep a backup");
            local++;
        }

        var copy = store.Duplicate(store.Events[created.EventId]);
        if (copy.EventId == created.EventId || File.Exists(store.StatePath(copy.EventId)))
        {
            Console.Error.WriteLine("FAIL duplicate did not get independent progress");
            local++;
        }

        var template = store.CreateGame();
        template.Name = "Library original";
        var instance = store.AddGameToEvent(copy, template);
        instance.Name = "Event copy";
        if (template.Name != "Library original" || copy.Games.Count != 1)
        {
            Console.Error.WriteLine("FAIL event game edited the library");
            local++;
        }

        store.DeleteGame(template.TemplateId);
        if (!store.Games.ContainsKey(template.TemplateId) == false || copy.Games.Count != 1)
        {
            Console.Error.WriteLine("FAIL deleting a template removed the event copy");
            local++;
        }

        var state = store.StateFor(copy.EventId);
        state.Activities["act-missing"] = new ActivityProgress { Status = ActivityProgressStatus.Live };
        state.CurrentActivityId = "act-missing";
        store.MarkState(copy.EventId);
        store.RefreshWarnings(copy.EventId);
        if (!store.StateWarnings.TryGetValue(copy.EventId, out var warnings) || warnings.Count == 0)
        {
            Console.Error.WriteLine("FAIL stale progress was silent");
            local++;
        }

        if (!File.ReadAllText(store.StatePath(copy.EventId)).Contains("act-missing", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("FAIL progress file was overwritten early");
            local++;
        }

        store.DropStaleProgress(copy.EventId);
        if (store.StateWarnings.ContainsKey(copy.EventId) || state.Activities.ContainsKey("act-missing"))
        {
            Console.Error.WriteLine("FAIL drop did not clear only the missing ids");
            local++;
        }

        var sample = File.ReadAllText(Path.Combine(examples, "event-starlight.json"));
        var imported = store.ImportEvent(sample, ImportChoice.Ask);
        if (!imported.Success)
        {
            Console.Error.WriteLine("FAIL sample import " + string.Join(" ", imported.Report.Errors));
            local++;
        }

        var send = File.ReadAllText(Path.Combine(examples, "game-send-or-delete.json"));
        var gameImport = store.ImportGame(send, ImportChoice.Ask);
        if (!gameImport.Success)
        {
            Console.Error.WriteLine("FAIL game import " + string.Join(" ", gameImport.Report.Errors));
            local++;
        }

        store.DeleteGame("tpl-send-or-delete");
        var starlight = store.Events["evt-starlight"];
        if (starlight.Games.All(game => game.InstanceId != "gme-send"))
        {
            Console.Error.WriteLine("FAIL sample event lost its game when the template was deleted");
            local++;
        }

        var party = store.Events["evt-starlight"];
        var partyState = store.StateFor(party.EventId);
        HostController.Start(party, partyState);
        HostController.Advance(party, partyState);
        store.MarkState(party.EventId);
        store.ResetParty(party.EventId);

        var fresh = store.StateFor(party.EventId);
        if (fresh.Hosting || fresh.CurrentActivityId is not null || fresh.Activities.Count > 0 || party.Schedule.Count != 8 || party.Status != EventStatus.Ready)
        {
            Console.Error.WriteLine("FAIL reset party did not return the event to the start");
            local++;
        }

        HostController.Start(party, store.StateFor(party.EventId));
        store.EndParty(party.EventId);
        var ended = store.StateFor(party.EventId);
        if (ended.Hosting || party.Status != EventStatus.Completed || party.Schedule.Count != 8)
        {
            Console.Error.WriteLine("FAIL end party did not keep the schedule");
            local++;
        }

        store.Select(party.EventId);
        store.Archive(party.EventId);
        if (party.Status != EventStatus.Archived || store.StateFor(party.EventId).Hosting || store.Config.SelectedEventId == party.EventId)
        {
            Console.Error.WriteLine("FAIL archive left the party selected");
            local++;
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("FAIL store tests threw " + ex.GetType().Name + ": " + ex.Message);
        local++;
    }
    finally
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // The temp folder can be inspected if a test left it locked.
        }
    }

    return local;
}

static T Read<T>(string path)
{
    var value = JsonIo.Read<T>(path) ?? throw new InvalidDataException(path + " was empty.");
    return value;
}

static string FindRepo()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Examples", "event-starlight.json")))
            return dir.FullName;
        dir = dir.Parent;
    }

    throw new DirectoryNotFoundException("Could not find the Examples folder.");
}

void Check(string name, Action body)
{
    try
    {
        body();
        Console.WriteLine("ok  " + name);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("FAIL " + name + ": " + ex.Message);
        Interlocked.Increment(ref failed);
    }
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

file sealed class QuietLog : ILog
{
    public void Info(string message)
    {
    }

    public void Error(Exception exception, string message)
    {
    }
}
