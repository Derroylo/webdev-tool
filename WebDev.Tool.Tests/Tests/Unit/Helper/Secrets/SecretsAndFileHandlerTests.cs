using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Secrets;
using WebDev.Tool.Helper.Secrets.Handler;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Secrets;

[Trait("Category", "Unit")]
public class SecretsAndFileHandlerTests
{
    [Fact]
    public void SecretsLoader_LoadFileSecrets_Should_Return_True_When_No_Secrets_Configured()
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var secretsConfig = new SecretsConfig(path, env, state);

        var loader = new SecretsLoader(
            Substitute.For<IDebugOutputHelper>(),
            secretsConfig,
            path,
            Substitute.For<ITranslationHelper>());

        loader.LoadFileSecrets(showMessages: false).Should().BeTrue();
    }

    [Fact]
    public void SecretsLoader_LoadFileSecrets_Should_Load_And_Write_File_Secret_And_Fail_When_Missing()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("secrets/auth/composer.json", "{\"github-oauth\": \"token\"}");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        path.GetRootDirectory().Returns(temp.Path);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var config = new Configuration();
        config.Secrets["composer"] = new SecretConfiguration
        {
            Source = new SecretSourceConfiguration { Group = "auth", Key = "composer" },
            Target = new SecretTargetConfiguration { File = "auth.json" }
        };
        var state = new ConfigState { AppConfig = config };
        var loader = new SecretsLoader(
            Substitute.For<IDebugOutputHelper>(),
            new SecretsConfig(path, env, state),
            path,
            Substitute.For<ITranslationHelper>());

        loader.LoadFileSecrets(showMessages: true).Should().BeTrue();
        File.ReadAllText(Path.Combine(temp.Path, "auth.json")).Should().Be("{\"github-oauth\": \"token\"}");

        // Missing secret returns false
        config.Secrets["missing"] = new SecretConfiguration
        {
            Source = new SecretSourceConfiguration { Group = "auth", Key = "nope" },
            Target = new SecretTargetConfiguration { File = "nope.json" }
        };
        loader.LoadFileSecrets(showMessages: false).Should().BeFalse();
    }

    [Fact]
    public void FileHandler_IsCorrectlyConfigured_Should_Create_Secrets_Dir_On_First_Call_Then_Return_True()
    {
        using var temp = new TempDirectory();
        var path = Substitute.For<IPathHelper>();
        path.GetRootDirectory().Returns(temp.Path);

        var handler = new FileHandler(path, Substitute.For<ITranslationHelper>());
        handler.SupportsFileLoad().Should().BeTrue();
        handler.SupportsFileWrite().Should().BeTrue();

        handler.IsCorrectlyConfigured().Should().BeFalse();
        Directory.Exists(Path.Combine(temp.Path, "secrets")).Should().BeTrue();
        handler.IsCorrectlyConfigured().Should().BeTrue();
    }

    [Fact]
    public void FileHandler_HandleLoadSecret_Should_Ignore_ZoneIdentifier_And_Format_MissingMessage()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("secrets/default/api.txt", "my-secret");
        temp.WriteFile("secrets/default/api.txt.Zone.Identifier", "zone");

        var path = Substitute.For<IPathHelper>();
        path.GetRootDirectory().Returns(temp.Path);
        var translation = Substitute.For<ITranslationHelper>();
        translation.GetString("missing_tpl").Returns("Missing #SECRET_FILE_NAME# in #SECRET_FILE_DIRECTORY# (#DOCKER_USERNAME#/#DOCKER_PASSWORD#) #COMPOSER_AUTH_SECRETS#");

        var handler = new FileHandler(path, translation);

        // Existing secret ignores Zone.Identifier
        var existing = new SecretConfiguration
        {
            Source = new SecretSourceConfiguration { Key = "api", Group = "default" },
            Target = new SecretTargetConfiguration { File = "out.txt" }
        };
        handler.HandleLoadSecret("api", existing, showMessages: false).Should().Be("my-secret");

        // Missing file with custom missing message & placeholders
        var missing = new SecretConfiguration
        {
            Source = new SecretSourceConfiguration { Key = "missing_key", Group = "default" },
            Target = new SecretTargetConfiguration
            {
                EnvVar = "MY_SECRET",
                ExpectedVars = ["USER_VAR", "PASS_VAR"],
                ExpectedSecrets = ["github.com"]
            },
            MissingMessage = "missing_tpl"
        };
        handler.HandleLoadSecret("missing", missing, showMessages: true).Should().BeNull();
        translation.Received(1).GetString("missing_tpl");

        // Missing group directory
        var missingDir = new SecretConfiguration
        {
            Source = new SecretSourceConfiguration { Key = "k", Group = "nonexistent-group" },
            Target = new SecretTargetConfiguration { File = "out.txt" }
        };
        handler.HandleLoadSecret("missing_dir", missingDir, showMessages: true).Should().BeNull();
    }

    [Fact]
    public void FileHandler_HandleWriteSecret_Should_Write_File_And_Handle_Error()
    {
        using var temp = new TempDirectory();
        var path = Substitute.For<IPathHelper>();
        path.GetWorkspacePath(false).Returns(temp.Path);

        var handler = new FileHandler(path, Substitute.For<ITranslationHelper>());
        var okSecret = new SecretConfiguration { Target = new SecretTargetConfiguration { File = "secret.env" } };
        handler.HandleWriteSecret("s1", "VAL=1", okSecret, showMessages: true).Should().BeTrue();
        File.ReadAllText(Path.Combine(temp.Path, "secret.env")).Should().Be("VAL=1");

        var badSecret = new SecretConfiguration { Target = new SecretTargetConfiguration { File = "no-such-dir/secret.env" } };
        handler.HandleWriteSecret("s2", "VAL=1", badSecret, showMessages: true).Should().BeFalse();
    }
}
