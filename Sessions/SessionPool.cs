using Microsoft.EntityFrameworkCore;
using rewise.Data;

namespace rewise.Sessions;

// The cross-library session pool with each question's answer history (FR-009, FR-011), in one query.
// The pool and the signal live here together, so there is no second source that could drift from the pool or drop
// the post-add filter: every answer subquery carries !IsPostAdd (FR-008). Only the filtered DbSets are used, so a
// foreign question or answer never reaches a candidate (FR-003).
public static class SessionPool
{
    public static Task<List<SessionCandidate>> LoadAsync(RewiseDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        // The pool: every question of a Ready article in the draw (not excluded, FR-006) whose post-add test is
        // completed. A freshly added article joins only after its first test, so a session never measures what was
        // read minutes ago. An excluded article's history is neither read nor deleted, so including it brings it back whole.
        return db.Questions
            .AsNoTracking()
            .Where(q => db.Articles.Any(a =>
                a.Id == q.ArticleId &&
                a.GenerationStatus == GenerationStatus.Ready &&
                a.ExcludedFromDrawAt == null &&
                db.TestSessions.Any(s => s.ArticleId == a.Id && s.IsPostAdd && s.CompletedAt != null)))
            .Select(q => new SessionCandidate(
                q.Id,
                db.Answers.Count(a => a.QuestionId == q.Id && !a.IsPostAdd),
                db.Answers.Count(a => a.QuestionId == q.Id && !a.IsPostAdd && !a.IsCorrect),
                db.Answers
                    .Where(a => a.QuestionId == q.Id && !a.IsPostAdd)
                    .Max(a => (DateTimeOffset?)a.AnsweredAt),
                // The latest counted answer; on an equal answered_at the wrong one wins, which keeps the question weak.
                db.Answers
                    .Where(a => a.QuestionId == q.Id && !a.IsPostAdd)
                    .OrderByDescending(a => a.AnsweredAt)
                    .ThenBy(a => a.IsCorrect)
                    .Select(a => !a.IsCorrect)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);
    }
}
