using SchoolLibrary.Data;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>What a quiz is made of, what the bank offers for it, and pinning several questions at once.</summary>
public class QuizCompositionServiceTests
{
    private const string Owner = "teacher-1";
    private const string Other = "teacher-2";

    // Математика (subject and grade) > Дроби: 3 questions worth 1, 2 and 5 points and a description;
    // История: 1 question; a section of another teacher: 1 question
    private sealed class Bank
    {
        public ApplicationDbContext Context { get; } = TestDbContextFactory.Create();
        public Quiz Quiz { get; } = new() { Title = "Тест", OwnerId = Owner };
        public Category Maths { get; } = new() { Name = "Математика" };
        public GradeLevel Fifth { get; } = new() { Number = 5 };
        public Section Root { get; }
        public Section Fractions { get; }
        public Section History { get; } = new() { Name = "История", OwnerId = Owner };
        public Section Foreign { get; } = new() { Name = "Чужд", OwnerId = Other };

        public Bank()
        {
            Root = new Section { Name = "Математика", OwnerId = Owner, Categories = { Maths }, GradeLevels = { Fifth } };
            Fractions = new Section { Name = "Дроби", OwnerId = Owner, Parent = Root };
            Context.AddRange(Quiz, Root, Fractions, History, Foreign);
            Add(Fractions, "Половинка", 1, 1);
            Add(Fractions, "Третинка", 2, 2);
            Add(Fractions, "Четвъртинка", 5, 3, QuestionType.ShortAnswer);
            Add(Fractions, "Прочети текста", 0, 4, QuestionType.Description);
            Add(History, "Кой е хан Аспарух?", 4, 1);
            Add(Foreign, "Таен въпрос", 1, 1);
            Context.SaveChanges();
        }

        private void Add(Section section, string text, int points, int order, QuestionType type = QuestionType.SingleChoice)
            => Context.Questions.Add(new Question { Section = section, Text = text, Points = points, Order = order, Type = type });

        public int Id(string text) => Context.Questions.Single(q => q.Text == text).Id;

        public QuizItemService Items => new(Context);

        public QuizCompositionService Service => new(Context, new SectionService(Context));
    }

    // ---------- Composition ----------

    [Fact]
    public async Task Composition_OfAnEmptyQuiz_IsEmpty()
    {
        var bank = new Bank();

        var composition = await bank.Service.GetCompositionAsync(bank.Quiz.Id);

        Assert.Empty(composition.Rows);
        Assert.Empty(composition.Topics);
        Assert.Equal((0, 0, 0), (composition.QuestionCount, composition.MinPoints, composition.MaxPoints));
    }

    [Fact]
    public async Task Composition_ShowsThePathAndTheSubjectOfTheRoot()
    {
        var bank = new Bank();
        await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Половинка"), Owner, false);
        await bank.Items.AddRandomSectionAsync(bank.Quiz.Id, bank.Fractions.Id, 1, Owner, false);

        var rows = (await bank.Service.GetCompositionAsync(bank.Quiz.Id)).Rows;

        Assert.All(rows, row =>
        {
            Assert.Equal("Математика > Дроби", row.Section!.Path);
            Assert.Equal("Математика", Assert.Single(row.Section.Subjects).Name);
            Assert.Equal(5, Assert.Single(row.Section.Grades).Number);
        });
        Assert.Equal(2, rows[1].Pool); // without the pinned question and the description
        Assert.False(rows[1].IsShort);
    }

    [Fact]
    public async Task Composition_CountsQuestionsAndPoints_AsARangeWhenADrawMayDiffer()
    {
        var bank = new Bank();
        await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Кой е хан Аспарух?"), Owner, false);
        await bank.Items.AddRandomSectionAsync(bank.Quiz.Id, bank.Fractions.Id, 2, Owner, false);

        var composition = await bank.Service.GetCompositionAsync(bank.Quiz.Id);

        Assert.Equal(3, composition.QuestionCount);
        Assert.Equal(4 + 1 + 2, composition.MinPoints);
        Assert.Equal(4 + 2 + 5, composition.MaxPoints);
        Assert.Equal(new[] { ("История", 1), ("Математика > Дроби", 2) }, composition.Topics.Select(t => (t.Section!.Path, t.Count)));
    }

    [Fact]
    public async Task Composition_DrawsThatAskForTooMany_CountOnlyWhatThereIs()
    {
        var bank = new Bank();
        await bank.Items.AddRandomSectionAsync(bank.Quiz.Id, bank.Fractions.Id, 2, Owner, false);
        await bank.Items.AddRandomSectionAsync(bank.Quiz.Id, bank.Fractions.Id, 10, Owner, false);

        var composition = await bank.Service.GetCompositionAsync(bank.Quiz.Id);

        Assert.Equal(3, composition.QuestionCount);
        Assert.Equal((8, 8), (composition.MinPoints, composition.MaxPoints));
        Assert.Equal(new[] { false, true }, composition.Rows.Select(r => r.IsShort));
    }

    [Fact]
    public async Task Composition_LeavesDescriptionsOut_AndCountsQuestionsOutsideTheBank()
    {
        var bank = new Bank();
        bank.Context.Questions.Add(new Question { QuizId = bank.Quiz.Id, Text = "Стар", Points = 3 });
        await bank.Context.SaveChangesAsync();
        await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Прочети текста"), Owner, false);

        var composition = await bank.Service.GetCompositionAsync(bank.Quiz.Id);

        Assert.Single(composition.Rows);
        Assert.Equal(1, composition.QuestionCount);
        Assert.Equal(3, composition.MinPoints);
        Assert.Null(Assert.Single(composition.Topics).Section);
    }

    // ---------- Offer ----------

    private static IEnumerable<string> Texts(BankOffer offer) => offer.Questions.Items.Select(q => q.Question.Text);

    [Fact]
    public async Task Offer_HasOnlyTheOwnersBank_InTreeOrder()
    {
        var bank = new Bank();

        var offer = await bank.Service.GetOfferAsync(bank.Quiz, new BankFilter());

        Assert.Equal(new[] { "Кой е хан Аспарух?", "Половинка", "Третинка", "Четвъртинка", "Прочети текста" }, Texts(offer));
        Assert.Equal(new[] { ("История", 0, 1), ("Математика", 0, 0), ("Дроби", 1, 3) }, offer.Topics.Select(t => (t.Name, t.Depth, t.QuestionCount)));
    }

    [Fact]
    public async Task Offer_MarksWhatIsAlreadyInTheQuiz()
    {
        var bank = new Bank();
        await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Половинка"), Owner, false);

        var offer = await bank.Service.GetOfferAsync(bank.Quiz, new BankFilter());

        Assert.Equal("Половинка", Assert.Single(offer.Questions.Items, q => q.AlreadyAdded).Question.Text);
        Assert.Equal(2, offer.Topics.Single(t => t.Name == "Дроби").Available);
    }

    [Fact]
    public async Task Offer_FiltersBySubjectGradeTopicTypeAndText()
    {
        var bank = new Bank();
        async Task<string[]> Find(BankFilter filter) => Texts(await bank.Service.GetOfferAsync(bank.Quiz, filter)).ToArray();

        Assert.Equal(4, (await Find(new BankFilter(CategoryId: bank.Maths.Id))).Length);
        Assert.Equal(4, (await Find(new BankFilter(GradeLevelId: bank.Fifth.Id))).Length);
        Assert.Equal(4, (await Find(new BankFilter(SectionId: bank.Root.Id))).Length); // with the subsections
        Assert.Equal(new[] { "Четвъртинка" }, await Find(new BankFilter(Type: QuestionType.ShortAnswer)));
        Assert.Equal(new[] { "Кой е хан Аспарух?" }, await Find(new BankFilter("  АСПАРУХ ")));
        Assert.Empty(await Find(new BankFilter("таен")));
    }

    [Fact]
    public async Task Offer_ForgetsATopicOutsideTheSubject()
    {
        var bank = new Bank();

        var offer = await bank.Service.GetOfferAsync(bank.Quiz, new BankFilter(CategoryId: bank.Maths.Id, SectionId: bank.History.Id));

        Assert.Null(offer.SectionId);
        Assert.Equal(4, offer.Questions.TotalCount);
    }

    [Fact]
    public async Task Offer_IsPaged_AndAPageTooFarIsTheLastOne()
    {
        var bank = new Bank();

        var offer = await bank.Service.GetOfferAsync(bank.Quiz, new BankFilter(), page: 9, pageSize: 2);

        Assert.Equal(3, offer.Questions.Page);
        Assert.Equal(new[] { "Прочети текста" }, Texts(offer));
    }

    [Fact]
    public async Task SearchBank_LooksInOneTeachersBank_OrInAllForTheAdministrator()
    {
        var bank = new Bank();

        var own = await bank.Service.SearchBankAsync(Owner, new BankFilter("А"));
        var foreign = await bank.Service.SearchBankAsync(Owner, new BankFilter("таен"));
        var all = await bank.Service.SearchBankAsync(null, new BankFilter("таен"));

        Assert.Equal(5, own.Questions.TotalCount);
        Assert.All(own.Questions.Items, q => Assert.False(q.AlreadyAdded));
        Assert.Empty(foreign.Questions.Items);
        Assert.Equal("Чужд", Assert.Single(all.Questions.Items).Path);
    }

    [Fact]
    public async Task SearchBank_WithoutASubject_KeepsTheSectionsThatHaveNone()
    {
        var bank = new Bank();

        var offer = await bank.Service.SearchBankAsync(Owner, new BankFilter(CategoryId: SectionFilter.NoSubject));

        Assert.Equal(new[] { "Кой е хан Аспарух?" }, Texts(offer)); // not "Дроби": its root has a subject
    }

    // ---------- Adding ----------

    [Fact]
    public async Task AddQuestions_PinsThemInOrder_AndSkipsThoseAlreadyThere()
    {
        var bank = new Bank();
        await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Третинка"), Owner, false);

        var result = await bank.Items.AddQuestionsAsync(bank.Quiz.Id,
            new[] { bank.Id("Четвъртинка"), bank.Id("Третинка"), bank.Id("Половинка"), bank.Id("Половинка") }, Owner, false);

        Assert.Equal(2, result.Value);
        var items = await bank.Items.GetItemsAsync(bank.Quiz.Id);
        Assert.Equal(new[] { "Третинка", "Четвъртинка", "Половинка" }, items.Select(i => i.Question!.Text));
        Assert.Equal(new[] { 1, 2, 3 }, items.Select(i => i.Order));
    }

    [Fact]
    public async Task AddQuestions_WithAForeignQuestion_AddsNothing()
    {
        var bank = new Bank();

        var result = await bank.Items.AddQuestionsAsync(bank.Quiz.Id, new[] { bank.Id("Половинка"), bank.Id("Таен въпрос") }, Owner, false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Empty(await bank.Items.GetItemsAsync(bank.Quiz.Id));
    }

    [Fact]
    public async Task AddQuestions_ChecksTheChoiceAndTheRights()
    {
        var bank = new Bank();
        var ids = new[] { bank.Id("Половинка") };

        Assert.Equal(ServiceError.Invalid, (await bank.Items.AddQuestionsAsync(bank.Quiz.Id, Array.Empty<int>(), Owner, false)).Error);
        Assert.Equal(ServiceError.Invalid, (await bank.Items.AddQuestionsAsync(bank.Quiz.Id, Enumerable.Range(1, 101).ToList(), Owner, false)).Error);
        Assert.Equal(ServiceError.Forbidden, (await bank.Items.AddQuestionsAsync(bank.Quiz.Id, ids, Other, false)).Error);
        Assert.Equal(ServiceError.NotFound, (await bank.Items.AddQuestionsAsync(999, ids, Owner, false)).Error);
        Assert.True((await bank.Items.AddQuestionsAsync(bank.Quiz.Id, ids, "admin", true)).Succeeded);
    }

    [Fact]
    public async Task AnotherTeachersQuestionsAndSections_CannotBeUsed()
    {
        var bank = new Bank();

        Assert.Equal(ServiceError.NotFound, (await bank.Items.AddFixedQuestionAsync(bank.Quiz.Id, bank.Id("Таен въпрос"), Owner, false)).Error);
        Assert.Equal(ServiceError.NotFound, (await bank.Items.AddRandomSectionAsync(bank.Quiz.Id, bank.Foreign.Id, 1, Owner, false)).Error);
    }
}
