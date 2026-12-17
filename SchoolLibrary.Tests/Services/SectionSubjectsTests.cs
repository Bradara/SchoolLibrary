using Microsoft.EntityFrameworkCore;
using SchoolLibrary.Data;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Common;
using SchoolLibrary.Services.Quizzes;

namespace SchoolLibrary.Tests.Services;

/// <summary>The subjects and grades of bank sections: saving them, the filters, the tiles and the picker in a test.</summary>
public class SectionSubjectsTests
{
    private const string Owner = "teacher-1";
    private const string Other = "teacher-2";

    private static (ApplicationDbContext Context, SectionService Service, Category Math, Category Bulgarian, GradeLevel Fifth, GradeLevel Sixth) Setup()
    {
        var context = TestDbContextFactory.Create();
        var math = new Category { Name = "Математика", Icon = "bi-calculator", Color = "#1d4ed8" };
        var bulgarian = new Category { Name = "Български език", Icon = "bi-book", Color = "#b91c1c" };
        var fifth = new GradeLevel { Number = 5 };
        var sixth = new GradeLevel { Number = 6 };
        context.AddRange(math, bulgarian, fifth, sixth);
        context.SaveChanges();
        return (context, new SectionService(context), math, bulgarian, fifth, sixth);
    }

    private static async Task<Section> CreateAsync(SectionService service, string name, int[] categories, int[] grades, string owner = Owner, int? parentId = null)
        => (await service.CreateAsync(new SectionInput(name, null, categories, grades), owner, parentId)).Value!;

    // ---------- saving ----------

    [Fact]
    public async Task CreateAsync_TopLevel_SavesSubjectsAndGrades()
    {
        var (context, service, math, bulgarian, fifth, _) = Setup();
        using var _ = context;

        var section = await CreateAsync(service, "Дроби", [math.Id, bulgarian.Id, math.Id], [fifth.Id]);

        var saved = await service.GetByIdAsync(section.Id);
        Assert.Equal(new[] { math.Id, bulgarian.Id }.Order(), saved!.Categories.Select(c => c.Id).Order());
        Assert.Equal(fifth.Id, Assert.Single(saved.GradeLevels).Id);
    }

    [Fact]
    public async Task CreateAsync_Subsection_TakesNoSubjectsOfItsOwn()
    {
        var (context, service, math, _, fifth, _) = Setup();
        using var _ = context;
        var root = await CreateAsync(service, "Математика 5", [math.Id], [fifth.Id]);

        var child = await CreateAsync(service, "Дроби", [math.Id], [fifth.Id], parentId: root.Id);

        var saved = await service.GetByIdAsync(child.Id);
        Assert.Empty(saved!.Categories);
        Assert.Empty(saved.GradeLevels);
    }

    [Fact]
    public async Task CreateAsync_WithoutLists_HasNone()
    {
        var (context, service, _, _, _, _) = Setup();
        using var _ = context;

        var section = (await service.CreateAsync(new SectionInput("Тема", null), Owner)).Value!;

        var saved = await service.GetByIdAsync(section.Id);
        Assert.Empty(saved!.Categories);
        Assert.Empty(saved.GradeLevels);
    }

    [Fact]
    public async Task CreateAsync_UnknownSubject_FailsAsInvalidAndSavesNothing()
    {
        var (context, service, math, _, _, _) = Setup();
        using var _ = context;

        var result = await service.CreateAsync(new SectionInput("Тема", null, [math.Id, 999], []), Owner);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal("Избран е непознат предмет.", result.Message);
        Assert.Empty(context.Sections);
    }

    [Fact]
    public async Task CreateAsync_UnknownGrade_FailsAsInvalid()
    {
        var (context, service, _, _, _, _) = Setup();
        using var _ = context;

        var result = await service.CreateAsync(new SectionInput("Тема", null, [], [999]), Owner);

        Assert.Equal(ServiceError.Invalid, result.Error);
        Assert.Equal("Избран е непознат клас.", result.Message);
    }

    [Fact]
    public async Task UpdateAsync_ReplacesSubjectsAndGrades()
    {
        var (context, service, math, bulgarian, fifth, sixth) = Setup();
        using var _ = context;
        var section = await CreateAsync(service, "Тема", [math.Id], [fifth.Id]);

        var result = await service.UpdateAsync(section.Id, new SectionInput("Тема", null, [bulgarian.Id, math.Id], [sixth.Id]), Owner, false);

        Assert.True(result.Succeeded);
        var saved = await service.GetByIdAsync(section.Id);
        Assert.Equal(new[] { math.Id, bulgarian.Id }.Order(), saved!.Categories.Select(c => c.Id).Order());
        Assert.Equal(sixth.Id, Assert.Single(saved.GradeLevels).Id);
    }

    [Fact]
    public async Task UpdateAsync_NullLists_KeepWhatTheSectionHas()
    {
        var (context, service, math, _, fifth, _) = Setup();
        using var _ = context;
        var section = await CreateAsync(service, "Тема", [math.Id], [fifth.Id]);

        await service.UpdateAsync(section.Id, new SectionInput("Ново име", null), Owner, false);

        var saved = await service.GetByIdAsync(section.Id);
        Assert.Equal("Ново име", saved!.Name);
        Assert.Equal(math.Id, Assert.Single(saved.Categories).Id);
        Assert.Equal(fifth.Id, Assert.Single(saved.GradeLevels).Id);
    }

    [Fact]
    public async Task UpdateAsync_EmptyLists_RemoveAll()
    {
        var (context, service, math, _, fifth, _) = Setup();
        using var _ = context;
        var section = await CreateAsync(service, "Тема", [math.Id], [fifth.Id]);

        await service.UpdateAsync(section.Id, new SectionInput("Тема", null, [], []), Owner, false);

        var saved = await service.GetByIdAsync(section.Id);
        Assert.Empty(saved!.Categories);
        Assert.Empty(saved.GradeLevels);
    }

    [Fact]
    public async Task UpdateAsync_MovedUnderAnotherSection_DropsItsOwnSubjects()
    {
        var (context, service, math, bulgarian, fifth, _) = Setup();
        using var _ = context;
        var root = await CreateAsync(service, "Корен", [bulgarian.Id], []);
        var section = await CreateAsync(service, "Тема", [math.Id], [fifth.Id]);

        var result = await service.UpdateAsync(section.Id, new SectionInput("Тема", null, [math.Id], [fifth.Id]), Owner, false, root.Id);

        Assert.True(result.Succeeded);
        var saved = await service.GetByIdAsync(section.Id);
        Assert.Empty(saved!.Categories);
        Assert.Empty(saved.GradeLevels);
    }

    [Fact]
    public async Task UpdateAsync_UnknownSubject_FailsAndKeepsTheOldOnes()
    {
        var (context, service, math, _, _, _) = Setup();
        using var _ = context;
        var section = await CreateAsync(service, "Тема", [math.Id], []);

        var result = await service.UpdateAsync(section.Id, new SectionInput("Друго", null, [999], []), Owner, false);

        Assert.Equal(ServiceError.Invalid, result.Error);
        var saved = await service.GetByIdAsync(section.Id);
        Assert.Equal("Тема", saved!.Name);
        Assert.Equal(math.Id, Assert.Single(saved.Categories).Id);
    }

    [Fact]
    public async Task GetAncestorsAsync_RootCarriesItsSubjects()
    {
        var (context, service, math, _, fifth, _) = Setup();
        using var _ = context;
        var root = await CreateAsync(service, "Корен", [math.Id], [fifth.Id]);
        var child = await CreateAsync(service, "Дете", [], [], parentId: root.Id);

        var ancestors = await service.GetAncestorsAsync(child.Id);

        Assert.Equal(math.Id, Assert.Single(Assert.Single(ancestors).Categories).Id);
        Assert.Equal(fifth.Id, Assert.Single(ancestors[0].GradeLevels).Id);
    }

    // ---------- the list and its filters ----------

    [Fact]
    public async Task GetManagedAsync_BySubject_KeepsOnlyThoseSections()
    {
        var (context, service, math, bulgarian, _, _) = Setup();
        using var _ = context;
        await CreateAsync(service, "Дроби", [math.Id], []);
        await CreateAsync(service, "Правопис", [bulgarian.Id], []);
        await CreateAsync(service, "Смесено", [math.Id, bulgarian.Id], []);

        var page = await service.GetManagedAsync(Owner, 1, 10, new SectionFilter(CategoryId: math.Id));

        Assert.Equal(new[] { "Дроби", "Смесено" }, page.Items.Select(i => i.Section.Name));
        Assert.All(page.Items, i => Assert.NotEmpty(i.Section.Categories));
    }

    [Fact]
    public async Task GetManagedAsync_ByGrade_KeepsOnlyThoseSections()
    {
        var (context, service, _, _, fifth, sixth) = Setup();
        using var _ = context;
        await CreateAsync(service, "Пети", [], [fifth.Id]);
        await CreateAsync(service, "Шести", [], [sixth.Id]);

        var page = await service.GetManagedAsync(Owner, 1, 10, new SectionFilter(GradeLevelId: sixth.Id));

        Assert.Equal("Шести", Assert.Single(page.Items).Section.Name);
    }

    [Fact]
    public async Task GetManagedAsync_Search_FindsTheNameDescriptionAndSubsectionNames()
    {
        var (context, service, _, _, _, _) = Setup();
        using var _ = context;
        await service.CreateAsync(new SectionInput("Дроби", null), Owner);
        await service.CreateAsync(new SectionInput("Числа", "обикновени ДРОБИ"), Owner);
        var root = (await service.CreateAsync(new SectionInput("Математика", null), Owner)).Value!;
        await service.CreateAsync(new SectionInput("Десетични дроби", null), Owner, root.Id);
        await service.CreateAsync(new SectionInput("Геометрия", null), Owner);

        var page = await service.GetManagedAsync(Owner, 1, 10, new SectionFilter(Search: "  дроби "));

        Assert.Equal(new[] { "Дроби", "Математика", "Числа" }, page.Items.Select(i => i.Section.Name));
    }

    [Fact]
    public async Task GetManagedAsync_OtherOwnersSectionsStayOut()
    {
        var (context, service, math, _, _, _) = Setup();
        using var _ = context;
        await CreateAsync(service, "Моят", [math.Id], []);
        await CreateAsync(service, "Чужд", [math.Id], [], Other);

        var page = await service.GetManagedAsync(Owner, 1, 10, new SectionFilter(CategoryId: math.Id));

        Assert.Equal("Моят", Assert.Single(page.Items).Section.Name);
    }

    [Fact]
    public async Task GetSubjectFacetsAsync_CountsTopLevelSectionsByBulgarianName()
    {
        var (context, service, math, bulgarian, fifth, sixth) = Setup();
        using var _ = context;
        var root = await CreateAsync(service, "А", [math.Id], [fifth.Id]);
        await CreateAsync(service, "Б", [math.Id, bulgarian.Id], [sixth.Id]);
        await CreateAsync(service, "В", [], []);
        await CreateAsync(service, "Подраздел", [], [], parentId: root.Id);
        await CreateAsync(service, "Чужд", [bulgarian.Id], [], Other);

        var all = await service.GetSubjectFacetsAsync(Owner);
        var sixthOnly = await service.GetSubjectFacetsAsync(Owner, new SectionFilter(CategoryId: math.Id, GradeLevelId: sixth.Id));

        Assert.Equal(new[] { ("Български език", 1), ("Математика", 2), ("Без предмет", 1) }, all.Select(f => (f.Name, f.Count)));
        Assert.Equal("bi-calculator", all[1].Icon);
        // the chosen subject does not narrow the tiles, the grade does
        Assert.Equal(new[] { ("Български език", 1), ("Математика", 1) }, sixthOnly.Select(f => (f.Name, f.Count)));
    }

    [Fact]
    public async Task GetSubjectFacetsAsync_Administrator_SeesEveryOwner()
    {
        var (context, service, math, _, _, _) = Setup();
        using var _ = context;
        await CreateAsync(service, "Моят", [math.Id], []);
        await CreateAsync(service, "Чужд", [math.Id], [], Other);

        var facets = await service.GetSubjectFacetsAsync(null);

        Assert.Equal(2, Assert.Single(facets).Count);
    }

    // ---------- the picker in a test ----------

    [Fact]
    public async Task GetAllForOwnerAsync_BySubject_KeepsTheRootsWithAllTheirSubsections()
    {
        var (context, service, math, bulgarian, _, _) = Setup();
        using var _ = context;
        var mathRoot = await CreateAsync(service, "Математика", [math.Id], []);
        var fractions = await CreateAsync(service, "Дроби", [], [], parentId: mathRoot.Id);
        await CreateAsync(service, "Десетични", [], [], parentId: fractions.Id);
        var bgRoot = await CreateAsync(service, "БЕЛ", [bulgarian.Id], []);
        await CreateAsync(service, "Правопис", [], [], parentId: bgRoot.Id);

        var sections = await service.GetAllForOwnerAsync(Owner, math.Id);

        Assert.Equal(new[] { "Десетични", "Дроби", "Математика" }, sections.Select(s => s.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetAllForOwnerAsync_BySubjectAndGrade_NeedsBoth()
    {
        var (context, service, math, _, fifth, sixth) = Setup();
        using var _ = context;
        await CreateAsync(service, "Пети", [math.Id], [fifth.Id]);
        await CreateAsync(service, "Шести", [math.Id], [sixth.Id]);

        var sections = await service.GetAllForOwnerAsync(Owner, math.Id, sixth.Id);

        Assert.Equal("Шести", Assert.Single(sections).Name);
    }

    [Fact]
    public async Task GetAllForOwnerAsync_WithoutFilter_ReturnsEverySection()
    {
        var (context, service, math, _, _, _) = Setup();
        using var _ = context;
        var root = await CreateAsync(service, "Корен", [math.Id], []);
        await CreateAsync(service, "Подраздел", [], [], parentId: root.Id);
        await CreateAsync(service, "Без предмет", [], []);
        await CreateAsync(service, "Чужд", [math.Id], [], Other);

        var sections = await service.GetAllForOwnerAsync(Owner);

        Assert.Equal(3, sections.Count);
    }

    [Fact]
    public void NormalizeSearch_CleansSpacesCaseAndLength()
    {
        Assert.Null(SectionService.NormalizeSearch("   "));
        Assert.Equal("обикновени дроби", SectionService.NormalizeSearch("  Обикновени \t ДРОБИ "));
        Assert.Equal(SectionService.MaxSearchLength, SectionService.NormalizeSearch(new string('а', 300))!.Length);
    }

    [Fact]
    public async Task NoSubject_IsTheLastTile_AndFiltersTheSectionsWithoutASubject()
    {
        var (context, service, math, _, fifth, _) = Setup();
        using var _ = context;
        await CreateAsync(service, "Дроби", [math.Id], [fifth.Id]);
        var bare = await CreateAsync(service, "Стар раздел", [], [fifth.Id]);
        await CreateAsync(service, "Подраздел", [], [], parentId: bare.Id);
        await CreateAsync(service, "Чужд", [], [], Other);

        var facets = await service.GetSubjectFacetsAsync(Owner);
        var page = await service.GetManagedAsync(Owner, 1, 10, new SectionFilter(CategoryId: SectionFilter.NoSubject));

        Assert.Equal(new[] { ("Математика", 1), (SectionFilter.NoSubjectName, 1) }, facets.Select(f => (f.Name, f.Count)));
        Assert.Equal("Стар раздел", Assert.Single(page.Items).Section.Name);
    }
}
