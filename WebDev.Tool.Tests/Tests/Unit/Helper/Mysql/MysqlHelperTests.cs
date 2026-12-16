using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Mysql;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Mysql;

[Trait("Category", "Unit")]
public class MysqlHelperTests
{
    private static (MysqlHelper Helper, IPathHelper Path, IEnvironmentHelper Env, IDockerComposeHelper Compose, IExecCommand Exec) CreateSut()
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var exec = Substitute.For<IExecCommand>();
        var helper = new MysqlHelper(path, env, compose, exec);
        return (helper, path, env, compose, exec);
    }

    [Fact]
    public void GetDatabaseServices_Should_Return_Empty_When_File_Missing_Or_Invalid()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _) = CreateSut();

        helper.GetDatabaseServices(Path.Combine(temp.Path, "nope.yml")).Should().BeEmpty();

        var invalid = temp.WriteFile("invalid.yml", "services: [unclosed");
        helper.GetDatabaseServices(invalid).Should().BeEmpty();
    }

    [Fact]
    public void GetDatabaseServices_Should_Detect_Mysql_And_Mariadb_Services_Only()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml",
            """
            services:
              web:
                image: nginx:latest
              db:
                image: mysql:8.0
              analytics:
                image: mariadb:11
              cache:
                image: redis:7
            """);

        var (helper, _, _, _, _) = CreateSut();
        var services = helper.GetDatabaseServices(composeFile);

        services.Should().BeEquivalentTo(["db", "analytics"]);
    }

    [Theory]
    [InlineData(null, "db")]
    [InlineData("", "db")]
    [InlineData("proj", null)]
    [InlineData("proj", "")]
    public void FindContainerId_Should_Return_Null_For_Missing_Parameters(string? project, string? service)
    {
        var (helper, _, _, _, exec) = CreateSut();
        helper.FindContainerId(project!, service!).Should().BeNull();
        exec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
    }

    [Fact]
    public void FindContainerId_Should_Return_First_ContainerId_From_Docker_Ps()
    {
        var (helper, _, _, _, exec) = CreateSut();
        exec.Exec(Arg.Is<string>(s => s.Contains("com.docker.compose.project=myproj") && s.Contains("com.docker.compose.service=db")))
            .Returns("abc123\ndef456\n");

        helper.FindContainerId("myproj", "db").Should().Be("abc123");
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE\n", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    public void IsContainerRunning_Should_Parse_Docker_Inspect_Output(string dockerOutput, bool expected)
    {
        var (helper, _, _, _, exec) = CreateSut();
        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns(dockerOutput);

        helper.IsContainerRunning("cid123").Should().Be(expected);
    }

    [Fact]
    public void IsContainerRunning_Should_Return_False_For_Empty_Id()
    {
        var (helper, _, _, _, _) = CreateSut();
        helper.IsContainerRunning("").Should().BeFalse();
    }

    [Fact]
    public void ExportDatabase_Should_Return_False_When_Parameters_Missing()
    {
        var (helper, _, _, _, _) = CreateSut();
        helper.ExportDatabase("", "/tmp/out.sql").Should().BeFalse();
        helper.ExportDatabase("cid", "").Should().BeFalse();
    }

    [Fact]
    public void ExportDatabase_Should_Return_False_When_Starting_Stopped_Container_Fails()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, exec) = CreateSut();
        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("false");
        exec.ExecWithExitCode("docker start cid123").Returns((1, "Error starting container"));

        helper.ExportDatabase("cid123", Path.Combine(temp.Path, "dump.sql.gz")).Should().BeFalse();
    }

    [Fact]
    public void ExportDatabase_Should_Export_Specific_Database_Uncompressed()
    {
        using var temp = new TempDirectory();
        var outFile = Path.Combine(temp.Path, "dumps", "app.sql");
        var (helper, _, _, _, exec) = CreateSut();

        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("true");
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("mysqldump") && s.Contains("mydb") && s.Contains("cat >")))
            .Returns(_ =>
            {
                File.WriteAllText(outFile, "-- sql dump");
                return (0, "");
            });

        helper.ExportDatabase("cid1", outFile, database: "mydb", compress: false).Should().BeTrue();
        File.Exists(outFile).Should().BeTrue();
        exec.DidNotReceive().Exec("docker stop cid1");
    }

    [Fact]
    public void ExportDatabase_Should_Start_And_Stop_Container_And_Write_Empty_Dump_When_No_User_Databases()
    {
        using var temp = new TempDirectory();
        var outFile = Path.Combine(temp.Path, "empty.sql.gz");
        var (helper, _, _, _, exec) = CreateSut();

        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("false");
        exec.ExecWithExitCode("docker start cid1").Returns((0, "cid1"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("information_schema.schemata"))).Returns((0, ""));

        helper.ExportDatabase("cid1", outFile, compress: true, debug: true).Should().BeTrue();
        exec.Received(1).Exec("docker stop cid1");
    }

    [Fact]
    public void ExportDatabase_Should_Return_False_When_Dump_Command_Fails()
    {
        using var temp = new TempDirectory();
        var outFile = Path.Combine(temp.Path, "fail.sql.gz");
        var (helper, _, _, _, exec) = CreateSut();

        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("true");
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("information_schema.schemata"))).Returns((0, "app_db\n"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("mysqldump"))).Returns((1, "Access denied"));

        helper.ExportDatabase("cid1", outFile, compress: true).Should().BeFalse();
    }

    [Fact]
    public void ImportDatabase_Should_Return_False_When_InputFile_Does_Not_Exist()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _) = CreateSut();

        helper.ImportDatabase("cid123", Path.Combine(temp.Path, "missing.sql")).Should().BeFalse();
    }

    [Fact]
    public void ImportDatabase_Should_Import_Gzip_File_And_Stop_Previously_Stopped_Container()
    {
        using var temp = new TempDirectory();
        var inputFile = temp.WriteFile("backup.sql.gz", "fake-gz");
        var (helper, _, _, _, exec) = CreateSut();

        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("false");
        exec.ExecWithExitCode("docker start cid2").Returns((0, "cid2"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("gunzip -c") && s.Contains("docker exec -i cid2") && s.Contains("'shop'")))
            .Returns((0, ""));

        helper.ImportDatabase("cid2", inputFile, database: "shop").Should().BeTrue();
        exec.Received(1).Exec("docker stop cid2");
    }

    [Fact]
    public void ImportDatabase_Should_Return_False_When_Import_Command_Fails()
    {
        using var temp = new TempDirectory();
        var inputFile = temp.WriteFile("backup.sql", "SELECT 1;");
        var (helper, _, _, _, exec) = CreateSut();

        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("true");
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("cat '") && s.Contains("docker exec -i cid2")))
            .Returns((1, "syntax error"));

        helper.ImportDatabase("cid2", inputFile).Should().BeFalse();
    }

    [Fact]
    public void BackupWorkspaceDatabases_Should_Skip_In_DevContainer_And_Backup_On_Host()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/docker-compose.yml", "services:\n  db:\n    image: mysql:8\n");

        var (helper, path, env, _, exec) = CreateSut();
        path.GetRootDirectory().Returns(temp.Path);

        // Inside devcontainer -> empty
        env.IsRunningInDevContainer().Returns(true);
        helper.BackupWorkspaceDatabases(temp.Path, "proj").Should().BeEmpty();

        // On host -> backs up db service
        env.IsRunningInDevContainer().Returns(false);
        exec.Exec(Arg.Is<string>(s => s.Contains("com.docker.compose.service=db"))).Returns("cid-db");
        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("true");
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("information_schema.schemata"))).Returns((0, ""));

        var backups = helper.BackupWorkspaceDatabases(temp.Path, "proj", debug: true);
        backups.Should().HaveCount(1);
        backups[0].ServiceName.Should().Be("db");
        backups[0].WasRunning.Should().BeTrue();
        backups[0].BackupFilePath.Should().EndWith("db.sql.gz");
    }

    [Fact]
    public void RestoreWorkspaceDatabases_Should_Recreate_Import_And_Stop_If_Not_Previously_Running()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile(".devcontainer/docker-compose.yml", "services:\n  db:\n    image: mysql:8\n");
        var dumpFile = temp.WriteFile("backups/db.sql.gz", "gz");

        var (helper, _, env, compose, exec) = CreateSut();
        env.IsRunningInDevContainer().Returns(false);
        compose.ResolveComposePorts(composeFile).Returns((string)null!);

        exec.ExecWithExitCode("docker compose version").Returns((0, "Docker Compose version v2.29.0"));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.StartsWith("docker compose") && s.Contains("up -d db"))).Returns((0, ""));
        exec.Exec(Arg.Is<string>(s => s.Contains("com.docker.compose.service=db"))).Returns("new-cid");
        exec.Exec(Arg.Is<string>(s => s.Contains("docker inspect"))).Returns("true");
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("ping"))).Returns((0, ""));
        exec.ExecWithExitCode(Arg.Is<string>(s => s.Contains("gunzip -c") && s.Contains("new-cid"))).Returns((0, ""));

        var backups = new List<MysqlBackupInfo>
        {
            new() { ServiceName = "db", ProjectName = "proj", BackupFilePath = dumpFile, WasRunning = false }
        };

        helper.RestoreWorkspaceDatabases(temp.Path, backups, debug: true).Should().BeTrue();
        exec.Received(1).Exec("docker stop new-cid");
    }
}
