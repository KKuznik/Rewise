using Microsoft.AspNetCore.Hosting;
using rewise.Generation;
using Xunit;

namespace rewise.Tests;

// The local stand-in for the model: its fixed set must pass the same validation as model output,
// and it must never be selectable outside Development.
public sealed class SampleQuestionGeneratorTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Sample_set_passes_the_question_set_validator()
    {
        var settings = new GenerationOptions();
        var generated = await new SampleQuestionGenerator().GenerateAsync(apiKey: null, "title", "content", CancellationToken.None);

        var questions = QuestionSetValidator.Validate(generated, settings.MinQuestions, settings.MaxQuestions, new Random(1));

        Assert.Equal(generated.Count, questions.Count);
    }

    [Fact]
    public void Sample_generator_outside_development_stops_startup()
    {
        using var production = api.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Generation:Generator", GenerationOptions.SampleGenerator);
        });

        var error = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Contains("Development", error.Message);
    }
}
