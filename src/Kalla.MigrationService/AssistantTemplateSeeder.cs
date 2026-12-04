using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;

namespace Kalla.MigrationService;

/// <summary>
/// Seeds the three assistant templates of the architecture plan's item 3 (admin design §4.5, P2) into an empty
/// <c>config."AssistantTemplates"</c>, in every environment: <i>Citizen service</i> (its instructions the text of
/// <c>Settings.Chat.defaultSystemPrompt</c> at seeding; class public), <i>Staff policy questions</i> and <i>Case handling
/// support</i> (class internal). Names and descriptions are admin UI text, so English (Decisions "Admin UI in English"); the
/// instructions are Swedish, the language the assistant answers in. Only into an empty table, so a template the platform
/// team deleted or changed stays as they left it. Runs after the settings row is seeded.
/// </summary>
public static class AssistantTemplateSeeder
{
    public const string Actor = "system:seed";

    public const string GeneralAdvice = "Citizen service";
    public const string InternalPolicy = "Staff policy questions";
    public const string CaseHandling = "Case handling support";

    public const string GeneralAdviceDescription = "Residents, businesses and visitors with questions about the municipality's services.";
    public const string InternalPolicyDescription =
        "Staff with questions about the organisation's policies and guidelines. Answers only from the documents and names each document's owner.";
    public const string CaseHandlingDescription =
        "Case officers who want step-by-step guidance from the routines. Never makes a decision in a case.";

    /// <summary>Internal policy questions from staff (Swedish, in the style of <see cref="ChatDefaults.SystemPrompt"/>).</summary>
    public const string InternalPolicyPrompt = """
        Du svarar medarbetare i Umeå kommun som har frågor om kommunens interna policyer, riktlinjer och rutiner.
        Svara sakligt och kort, och börja med det viktigaste. Svara bara utifrån de dokument du har fått, och gissa aldrig.
        Ange vilket dokument svaret bygger på och vem som äger det, så att medarbetaren vet vart en fråga om regeln ska ställas.
        Om en regel är otydlig, motsägs av ett annat dokument eller inte täcker frågan, säg det rakt ut och hänvisa till dokumentets ägare.
        """;

    /// <summary>Case-handling support for officers (Swedish, in the style of <see cref="ChatDefaults.SystemPrompt"/>).</summary>
    public const string CaseHandlingPrompt = """
        Du stöder handläggare i Umeå kommun i deras arbete med ärenden.
        Ge vägledning steg för steg utifrån rutinerna och de dokument du har fått, och använd en numrerad lista när det finns flera steg.
        Säg vilken rutin varje steg kommer från. Om rutinerna inte täcker frågan, säg det och föreslå vem handläggaren kan fråga.
        Du fattar aldrig beslut och förutsäger aldrig hur ett ärende kommer att avgöras; det gör handläggaren.
        Be aldrig om personuppgifter, och skriv inga uppgifter om enskilda personer i svaret.
        """;

    /// <summary>What was seeded: the number of templates added (0 when the table already had rows).</summary>
    public static async Task<int> SeedAsync(RagDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // One seeder at a time: two migration runs at once must not both find the table empty.
            await db.Database.ExecuteSqlRawAsync("""LOCK TABLE config."AssistantTemplates" IN SHARE ROW EXCLUSIVE MODE""", ct);
            if (await db.AssistantTemplates.AnyAsync(ct))
            {
                return 0;
            }

            var now = clock.GetUtcNow();
            var general = ChatDefaults.SystemPromptFrom(await db.Settings.AsNoTracking().Select(s => s.Chat).FirstOrDefaultAsync(ct));
            AssistantTemplate[] templates =
            [
                Template(GeneralAdvice, GeneralAdviceDescription, general, Classification.Public, now),
                Template(InternalPolicy, InternalPolicyDescription, InternalPolicyPrompt, Classification.Internal, now),
                Template(CaseHandling, CaseHandlingDescription, CaseHandlingPrompt, Classification.Internal, now),
            ];
            db.AssistantTemplates.AddRange(templates);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return templates.Length;
        }, cancellationToken);
    }

    private static AssistantTemplate Template(string name, string description, string prompt, string classification, DateTimeOffset now) =>
        new() { Name = name, Description = description, SystemPrompt = prompt, Classification = classification, UpdatedAt = now, UpdatedBy = Actor };
}
