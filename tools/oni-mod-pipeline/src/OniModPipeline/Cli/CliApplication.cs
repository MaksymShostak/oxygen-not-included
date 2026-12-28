using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.ModBuild;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ModTest;
using MaksymShostak.OniModPipeline.Processes;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Readme;
using MaksymShostak.OniModPipeline.Serialization;
using MaksymShostak.OniModPipeline.SourceControl;
using MaksymShostak.OniModPipeline.WorkshopListing;
using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Catalogs;

namespace MaksymShostak.OniModPipeline.Cli;

internal static class CliApplication
{
    private const int MaximumGameBuildMetadataBytes = 64 * 1024;

    internal static RootCommand CreateRootCommand() =>
        CreateRootCommand(CreateDefaultServices(GameInstallationCandidateSource.CreateDefault));

    internal static RootCommand CreateRootCommand(PipelineServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var rootCommand = new RootCommand(
            "Prepare tested ONI mod release candidates for manual Workshop upload.");
        rootCommand.Subcommands.Add(CreateDiagnoseCommand(services));
        rootCommand.Subcommands.Add(CreateValidateCommand(services));
        rootCommand.Subcommands.Add(CreateInspectCatalogsCommand(services));
        rootCommand.Subcommands.Add(CreateSyncReadmeCommand(services));
        rootCommand.Subcommands.Add(CreateSyncBuildFloorCommand(services));
        rootCommand.Subcommands.Add(CreateBuildCommand(services));
        rootCommand.Subcommands.Add(CreateTestCommand(services));
        rootCommand.Subcommands.Add(RetailPlayerCommand.Create());
        rootCommand.Subcommands.Add(WorkshopMediaCommand.Create());
        rootCommand.Subcommands.Add(CreatePrepareReleaseCommand(services));
        rootCommand.Subcommands.Add(CreateInstallCommand(services));
        rootCommand.Subcommands.Add(CreateRecordAcceptanceCommand(services));
        rootCommand.Subcommands.Add(CreateVerifyReleaseCommand(services));
        return rootCommand;
    }

    /// <summary>Defer profile folder and Steam registry reads until a command needs environment discovery.</summary>
    internal static PipelineServices CreateDefaultServices(
        Func<GameInstallationCandidateSource> createCandidateSource,
        IExternalProcessRunner? processRunner = null)
    {
        processRunner ??= new ExternalProcessRunner();
        var gitRepositoryInspector = new GitRepositoryInspector();
        return new PipelineServices(
            new ModProfileLocator(),
            new ModProfileLoader(),
            new ModProfileValidator(),
            new OniMetadataReader(),
            new Lazy<EnvironmentDiscoveryService>(() => new EnvironmentDiscoveryService(
                processRunner,
                new EnvironmentVariableSource(),
                createCandidateSource(),
                new SteamLibraryCatalog())),
            gitRepositoryInspector,
            new WorkshopListingValidator(),
            ReleaseCandidatePreparer.CreateDefault(
                processRunner,
                gitRepositoryInspector),
            ModInstaller.CreateDefault(),
            AcceptanceRecorder.CreateDefault(new SystemAcceptanceConsole()),
            ReleaseCandidateVerifier.CreateDefault(),
            processRunner);
    }

    internal static async Task<int> InvokeAsync(
        string[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            var parseResult = CreateRootCommand().Parse(args);
            if (parseResult.Errors.Count > 0)
            {
                foreach (var parseError in parseResult.Errors)
                {
                    parseResult.InvocationConfiguration.Error.Write(parseError.Message);
                    parseResult.InvocationConfiguration.Error.Write('\n');
                }

                return (int)PipelineExitCode.InvalidInput;
            }

            return await parseResult.InvokeAsync(cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return DiagnosticRenderer.Render(
                UnexpectedFailure<object>(exception),
                OutputFormat.Human,
                Console.Out,
                Console.Error);
        }
    }

    private static Command CreateDiagnoseCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var command = new Command(
            "diagnose",
            "Report the resolved read-only ONI mod development environment.");
        options.AddTo(command);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await DiagnoseAsync(
                services,
                options.GetModPath(parseResult),
                options.GetEnvironmentRequest(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateValidateCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var forReleaseOption = new Option<bool>("--for-release")
        {
            Description =
                "Require every contributing source path to be tracked, committed, and clean."
        };
        var command = new Command(
            "validate",
            "Validate an ONI mod profile, metadata, environment, and declared inputs.");
        options.AddTo(command, includeCatalogs: true);
        command.Options.Add(forReleaseOption);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await ValidateAsync(
                services,
                options.GetModPath(parseResult),
                options.GetEnvironmentRequest(parseResult),
                parseResult.GetValue(forReleaseOption),
                options.GetPythonPath(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateInspectCatalogsCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var command = new Command("inspect-catalogs", "Export declared Options entries with decoded values and raw catalog blocks.");
        options.AddTo(command, includeEnvironment: false, includeCatalogs: true);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var located = services.ProfileLocator.Locate(options.GetModPath(parseResult));
            OperationResult<JsonElement?> result;
            if (!located.IsSuccess) result = ConvertFailure<string, JsonElement?>(located);
            else
            {
                var loaded = services.ProfileLoader.Load(located.Value!);
                if (!loaded.IsSuccess) result = ConvertFailure<ModProfile, JsonElement?>(loaded);
                else
                {
                    var metadata = services.MetadataReader.Read(loaded.Value!);
                    if (!metadata.IsSuccess) result = ConvertFailure<OniMetadata, JsonElement?>(metadata);
                    else
                    {
                        var valid = services.ProfileValidator.Validate(loaded.Value!, metadata.Value!);
                        result = !valid.IsSuccess ? ConvertFailure<ModProfile, JsonElement?>(valid) :
                            await new CatalogRunner(services.ProcessRunner).RunAsync(loaded.Value!, "inspect", options.GetPythonPath(parseResult), cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            return DiagnosticRenderer.Render(result, options.GetOutputFormat(parseResult), parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateSyncBuildFloorCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var write = new Option<bool>("--write") { Description = "Update only the owned Klei metadata scalar." };
        var command = new Command("sync-build-floor", "Check the minimum ONI build against the selected private reference catalog.");
        options.AddTo(command, includeEnvironment: false, includeCatalogs: true);
        command.Options.Add(write);
        command.SetAction(async (parse, token) =>
        {
            var result = await SyncBuildFloorAsync(services, options.GetModPath(parse), options.GetPythonPath(parse),
                parse.GetValue(write), token);
            return DiagnosticRenderer.Render(result, options.GetOutputFormat(parse), parse.InvocationConfiguration.Output,
                parse.InvocationConfiguration.Error);
        });
        return command;
    }

    private static async Task<OperationResult<OniMetadata>> SyncBuildFloorAsync(PipelineServices services, string modPath,
        string? pythonPath, bool write, CancellationToken token)
    {
        var located = services.ProfileLocator.Locate(modPath);
        if (!located.IsSuccess) return ConvertFailure<string, OniMetadata>(located);
        var loaded = services.ProfileLoader.Load(located.Value!);
        if (!loaded.IsSuccess) return ConvertFailure<ModProfile, OniMetadata>(loaded);
        var profile = loaded.Value!;
        var root = GitWorktreeLocator.RequireRoot(profile.ModRoot);
        if (!root.IsSuccess) return ConvertFailure<string, OniMetadata>(root);
        var selected = await GameReferenceCatalog.ReadSelectedBuildAsync(services.ProcessRunner, root.Value!, pythonPath, token);
        return selected.IsSuccess ? services.MetadataReader.SynchronizeMinimumBuild(profile, selected.Value, write)
            : ConvertFailure<int, OniMetadata>(selected);
    }

    private static Command CreateSyncReadmeCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var check = new Option<bool>("--check") { Description = "Report README drift without writing." };
        var package = new Option<string?>("--converter-package") { Description = "Installed steam-community-bbcode package directory; defaults to repository node_modules." };
        AddExplicitPathValidator(package);
        var command = new Command("sync-readme", "Synchronize generated Workshop description GFM into the configured README block.");
        options.AddTo(command, includeEnvironment: false);
        command.Options.Add(check);
        command.Options.Add(package);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await SyncReadmeAsync(services, options.GetModPath(parseResult), parseResult.GetValue(package), parseResult.GetValue(check), cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(result, options.GetOutputFormat(parseResult), parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static async Task<OperationResult<ReadmeSynchronization>> SyncReadmeAsync(
        PipelineServices services, string modPath, string? packageDirectory, bool check, CancellationToken cancellationToken)
    {
        var located = services.ProfileLocator.Locate(modPath);
        if (!located.IsSuccess) return ConvertFailure<string, ReadmeSynchronization>(located);
        var loaded = services.ProfileLoader.Load(located.Value!);
        if (!loaded.IsSuccess) return ConvertFailure<ModProfile, ReadmeSynchronization>(loaded);
        var profile = loaded.Value!;
        var metadata = services.MetadataReader.Read(profile);
        if (!metadata.IsSuccess) return ConvertFailure<OniMetadata, ReadmeSynchronization>(metadata);
        var valid = services.ProfileValidator.Validate(profile, metadata.Value!);
        if (!valid.IsSuccess) return ConvertFailure<ModProfile, ReadmeSynchronization>(valid);
        if (profile.Readme is null)
            return new OperationResult<ReadmeSynchronization>(null, [DiagnosticCatalog.ReadmeSynchronizationFailed("The profile has no [readme] repository-path declaration.")], PipelineExitCode.InvalidInput);
        var rootResult = GitWorktreeLocator.RequireRoot(profile.ModRoot);
        if (!rootResult.IsSuccess) return ConvertFailure<string, ReadmeSynchronization>(rootResult);
        var listing = await services.WorkshopListingValidator.ValidateAsync(profile, cancellationToken).ConfigureAwait(false);
        if (!listing.IsSuccess) return ConvertFailure<WorkshopListingValidation, ReadmeSynchronization>(listing);
        try
        {
            var root = rootResult.Value!;
            var report = await new ReadmeSynchronizer(new InstalledBbcodeConverter(services.ProcessRunner), new InstalledMarkdownCanonicalizer(services.ProcessRunner)).SynchronizeAsync(
                root, profile.Readme, listing.Value!.Description,
                packageDirectory is null ? Path.Combine(root, "node_modules", "steam-community-bbcode") : Path.GetFullPath(packageDirectory), check, cancellationToken).ConfigureAwait(false);
            return check && report.HasDrift
                ? new OperationResult<ReadmeSynchronization>(report, [DiagnosticCatalog.ReadmeSynchronizationFailed("The configured README description is stale; run sync-readme before committing release inputs.")], PipelineExitCode.ReleaseNotReady)
                : Success(report);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            return new OperationResult<ReadmeSynchronization>(null, [DiagnosticCatalog.ReadmeSynchronizationFailed(exception.Message)], PipelineExitCode.InvalidInput);
        }
    }

    private static Command CreateBuildCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var configurationOption = new Option<string?>("--configuration")
        {
            Description =
                "MSBuild configuration override; defaults to the profile build configuration."
        };
        configurationOption.Validators.Add(result =>
        {
            var value = result.GetValueOrDefault<string?>();
            if (value is not null &&
                (string.IsNullOrWhiteSpace(value) ||
                 value.Contains('"') ||
                 value.Any(char.IsControl)))
            {
                result.AddError(
                    "Option '--configuration' must be nonempty and contain no control characters or double quotes.");
            }
        });

        var command = new Command(
            "build",
            "Build an ONI mod into a new isolated artifact run.");
        options.AddTo(command, includeCatalogs: true);
        command.Options.Add(configurationOption);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await BuildAsync(
                services,
                options.GetModPath(parseResult),
                options.GetEnvironmentRequest(parseResult),
                parseResult.GetValue(configurationOption),
                options.GetPythonPath(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateTestCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var command = new Command(
            "test",
            "Run every declared mod test project into a new evidence directory.");
        options.AddTo(command, includeCatalogs: true);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await TestAsync(
                services,
                options.GetModPath(parseResult),
                options.GetEnvironmentRequest(parseResult),
                options.GetPythonPath(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreatePrepareReleaseCommand(PipelineServices services)
    {
        var options = new CommandOptions();
        var command = new Command(
            "prepare-release",
            "Prepare one immutable awaiting-acceptance ONI release candidate.");
        options.AddTo(command, includeCatalogs: true);
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await PrepareReleaseAsync(
                services,
                options.GetModPath(parseResult),
                options.GetEnvironmentRequest(parseResult),
                options.GetPythonPath(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateInstallCommand(PipelineServices services)
    {
        var options = new CommandOptions(defaultModToCurrentDirectory: false);
        var candidateOption = new Option<string?>("--candidate")
        {
            Description = "Exact manifest-verified release-candidate directory to install."
        };
        var buildResultOption = new Option<string?>("--build-result")
        {
            Description =
                "Exact build-result.json to install together with the explicit --mod profile."
        };
        var targetOption = new Option<string?>("--target")
        {
            Description = "Guarded ONI installation target: dev or local."
        };
        AddExplicitPathValidator(candidateOption);
        AddExplicitPathValidator(options.ModOption);
        AddExplicitPathValidator(buildResultOption);
        targetOption.Validators.Add(result =>
        {
            var value = result.GetValueOrDefault<string?>();
            if (value is not null && value is not ("dev" or "local"))
            {
                result.AddError("Option '--target' accepts only 'dev' or 'local'.");
            }
        });

        var command = new Command(
            "install",
            "Install one exact candidate or explicit development build with ownership guards.");
        options.AddTo(command);
        command.Options.Add(candidateOption);
        command.Options.Add(buildResultOption);
        command.Options.Add(targetOption);
        command.Validators.Add(result =>
        {
            var candidate = result.GetValue(candidateOption);
            var mod = result.GetValue(options.ModOption);
            var buildResult = result.GetValue(buildResultOption);
            var candidateForm = candidate is not null &&
                mod is null &&
                buildResult is null;
            var developmentForm = candidate is null &&
                mod is not null &&
                buildResult is not null;
            if (!candidateForm && !developmentForm)
            {
                result.AddError(
                    "Command 'install' requires exactly one source form: --candidate, or --mod together with --build-result.");
            }

            if (result.GetValue(targetOption) is null)
            {
                result.AddError("Command 'install' requires '--target dev' or '--target local'.");
            }
        });
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await InstallAsync(
                services,
                options.GetOptionalModPath(parseResult),
                parseResult.GetValue(candidateOption),
                parseResult.GetValue(buildResultOption),
                ParseInstallTarget(parseResult.GetValue(targetOption)!),
                options.GetEnvironmentRequest(parseResult),
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                options.GetOutputFormat(parseResult),
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateRecordAcceptanceCommand(PipelineServices services)
    {
        var candidateOption = new Option<string?>("--candidate")
        {
            Description =
                "Exact installed release-candidate directory whose acceptance results will be recorded."
        };
        var testerOption = new Option<string?>("--tester")
        {
            Description =
                "Optional nonempty tester name for human observations. Retail-only plans ignore a supplied name."
        };
        var retailEvidenceOption = new Option<string?>("--retail-evidence")
        {
            Description = "Operator-selected evidence file for the immutable plan's retail-player checks."
        };
        AddExplicitPathValidator(candidateOption);
        AddExplicitPathValidator(retailEvidenceOption);
        testerOption.Validators.Add(result =>
        {
            var value = result.GetValueOrDefault<string?>();
            if (value is not null && string.IsNullOrWhiteSpace(value))
            {
                result.AddError("Option '--tester' requires a nonempty display name.");
            }
        });

        var command = new Command(
            "record-acceptance",
            "Record write-once results for an installed candidate. Only plans with human observations prompt for input.");
        command.Options.Add(candidateOption);
        command.Options.Add(testerOption);
        command.Options.Add(retailEvidenceOption);
        command.Validators.Add(result =>
        {
            if (result.GetValue(candidateOption) is null)
            {
                result.AddError("Command 'record-acceptance' requires '--candidate'.");
            }
        });
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await services.AcceptanceRecorder.RecordAsync(
                Path.GetFullPath(parseResult.GetValue(candidateOption)!),
                parseResult.GetValue(testerOption),
                parseResult.GetValue(retailEvidenceOption) is { } evidence ? Path.GetFullPath(evidence) : null,
                cancellationToken).ConfigureAwait(false);
            return DiagnosticRenderer.Render(
                result,
                OutputFormat.Human,
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static Command CreateVerifyReleaseCommand(PipelineServices services)
    {
        var candidateOption = new Option<string?>("--candidate")
        {
            Description =
                "Exact release-candidate directory whose upload readiness will be verified."
        };
        var formatOption = new Option<string>("--format")
        {
            Description = "Output format: human or json.",
            DefaultValueFactory = _ => "human"
        };
        var retailEvidenceOption = new Option<string?>("--retail-evidence")
        {
            Description = "Original private evidence bundle for replaying recorded retail-player acceptance."
        };
        AddExplicitPathValidator(candidateOption);
        AddExplicitPathValidator(retailEvidenceOption);
        formatOption.Validators.Add(result =>
        {
            var value = result.GetValueOrDefault<string>();
            if (!string.Equals(value, "human", StringComparison.Ordinal) &&
                !string.Equals(value, "json", StringComparison.Ordinal))
            {
                result.AddError("Option '--format' accepts only 'human' or 'json'.");
            }
        });

        var command = new Command(
            "verify-release",
            "Deterministically verify one candidate for deliberate manual ONI Uploader handoff.");
        command.Options.Add(candidateOption);
        command.Options.Add(formatOption);
        command.Options.Add(retailEvidenceOption);
        command.Validators.Add(result =>
        {
            if (result.GetValue(candidateOption) is null)
            {
                result.AddError("Command 'verify-release' requires '--candidate'.");
            }
        });
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var result = await services.ReleaseCandidateVerifier.VerifyAsync(
                Path.GetFullPath(parseResult.GetValue(candidateOption)!),
                parseResult.GetValue(retailEvidenceOption) is { } evidence ? Path.GetFullPath(evidence) : null,
                cancellationToken).ConfigureAwait(false);
            var format = string.Equals(
                parseResult.GetValue(formatOption),
                "json",
                StringComparison.Ordinal)
                ? OutputFormat.Json
                : OutputFormat.Human;
            return DiagnosticRenderer.Render(
                result,
                format,
                parseResult.InvocationConfiguration.Output,
                parseResult.InvocationConfiguration.Error);
        });
        return command;
    }

    private static async Task<OperationResult<DiagnoseReport>> DiagnoseAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        CancellationToken cancellationToken)
    {
        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, DiagnoseReport>(contextResult);
        }

        var context = contextResult.Value!;
        var provenanceResult = await services.GitRepositoryInspector.InspectAsync(
            context.Profile,
            typeof(CliApplication).Assembly.Location,
            cancellationToken).ConfigureAwait(false);
        var provenance = provenanceResult.IsSuccess ? provenanceResult.Value : null;
        var environment = context.Environment;
        var report = new DiagnoseReport(
            environment.DotnetSdkVersion,
            environment.OperatingSystem,
            environment.Architecture,
            provenance?.WorktreeRoot,
            context.Profile.ModRoot,
            environment.GameDirectory,
            environment.OniManagedAssemblyDirectory,
            environment.UserDataDirectory,
            environment.DevelopmentModsDirectory,
            environment.LocalModsDirectory,
            environment.ArtifactsDirectory,
            TryReadGameBuildMetadata(environment.GameDirectory),
            IsUploaderPresent(environment.GameDirectory));
        return Success(report);
    }

    private static async Task<OperationResult<ValidationReport>> ValidateAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        bool forRelease,
        string? pythonPath,
        CancellationToken cancellationToken)
    {
        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, ValidationReport>(contextResult);
        }

        var context = contextResult.Value!;
        var catalogs = await new CatalogRunner(services.ProcessRunner).RunAsync(context.Profile, "check", pythonPath, cancellationToken).ConfigureAwait(false);
        if (!catalogs.IsSuccess) return ConvertFailure<JsonElement?, ValidationReport>(catalogs);
        var listingResult = await services.WorkshopListingValidator
            .ValidateAsync(context.Profile, cancellationToken)
            .ConfigureAwait(false);
        if (!listingResult.IsSuccess)
        {
            return ConvertFailure<WorkshopListingValidation, ValidationReport>(listingResult);
        }

        var retail = forRelease ? await SelectRetailReleaseInputsAsync(context, cancellationToken).ConfigureAwait(false) : null;
        if (retail is { IsSuccess: false })
        {
            return ConvertFailure<RetailReleaseInputs, ValidationReport>(retail);
        }
        var provenanceResult = await services.GitRepositoryInspector.InspectAsync(
            context.Profile,
            typeof(CliApplication).Assembly.Location,
            cancellationToken, retail?.Value?.Paths).ConfigureAwait(false);
        if (forRelease && !provenanceResult.IsSuccess)
        {
            return ConvertFailure<GitProvenance, ValidationReport>(provenanceResult);
        }

        var provenance = provenanceResult.IsSuccess ? provenanceResult.Value : null;
        if (forRelease && provenance is { IsClean: false })
        {
            var dirtyPaths = string.Join(
                ", ",
                provenance.DirtyPaths.Select(path => $"'{path}'"));
            return new OperationResult<ValidationReport>(
                null,
                [DiagnosticCatalog.DirtyReleaseInput(
                    $"Dirty contributing paths: {dirtyPaths}.")],
                PipelineExitCode.ReleaseNotReady);
        }

        if (forRelease)
        {
            var preflight = await new RetailReleasePreflight(services.ProcessRunner)
                .VerifyAsync(context.Profile, context.Metadata, provenance!, retail?.Value, pythonPath, cancellationToken)
                .ConfigureAwait(false);
            if (!preflight.IsSuccess) return ConvertFailure<bool, ValidationReport>(preflight);
        }

        if (forRelease && context.Profile.Readme is not null)
        {
            var readme = await new ReadmeReleaseValidator(new ReadmeSynchronizer(new InstalledBbcodeConverter(services.ProcessRunner), new InstalledMarkdownCanonicalizer(services.ProcessRunner)))
                .ValidateAsync(context.Profile, provenance!.WorktreeRoot, cancellationToken).ConfigureAwait(false);
            if (!readme.IsSuccess) return ConvertFailure<ReadmeSynchronization, ValidationReport>(readme);
        }

        return Success(new ValidationReport(
            forRelease,
            provenance?.IsClean ?? false,
            provenance?.WorktreeRoot,
            provenance?.Commit,
            context.Profile.ModRoot,
            context.Metadata.StaticId,
            context.Metadata.Version,
            context.Environment.DotnetSdkVersion) { Catalogs = catalogs.Value });
    }

    private static async Task<OperationResult<string>> BuildAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        string? configuration,
        string? pythonPath,
        CancellationToken cancellationToken)
    {
        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, string>(contextResult);
        }

        var context = contextResult.Value!;
        var provenanceResult = await services.GitRepositoryInspector.InspectAsync(
            context.Profile,
            typeof(CliApplication).Assembly.Location,
            cancellationToken).ConfigureAwait(false);
        if (!provenanceResult.IsSuccess)
        {
            return ConvertFailure<GitProvenance, string>(provenanceResult);
        }

        var catalogs = await new CatalogRunner(services.ProcessRunner).RunAsync(context.Profile, "check", pythonPath, cancellationToken).ConfigureAwait(false);
        if (!catalogs.IsSuccess) return ConvertFailure<JsonElement?, string>(catalogs);
        var provenance = provenanceResult.Value!;
        var runRoot = CreateRunRoot(
            context.Environment.ArtifactsDirectory,
            "builds",
            context.Metadata.StaticId);
        var selectedConfiguration = configuration ??
            context.Profile.Build?.Configuration ??
            "Release";
        var builder = new ModBuilder(
            services.ProcessRunner,
            new Utf8ArtifactWriter());
        var buildResult = await builder.BuildAsync(
            new BuildRequest(
                context.Profile,
                context.Environment,
                selectedConfiguration,
                runRoot,
                context.Metadata.Version,
                provenance.Commit),
            cancellationToken).ConfigureAwait(false);
        if (!buildResult.IsSuccess)
        {
            return ConvertFailure<BuildResult, string>(buildResult);
        }

        return Success(Path.Combine(runRoot, "build-result.json"));
    }

    private static async Task<OperationResult<string>> TestAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        string? pythonPath,
        CancellationToken cancellationToken)
    {
        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, string>(contextResult);
        }

        var context = contextResult.Value!;
        var provenanceResult = await services.GitRepositoryInspector.InspectAsync(
            context.Profile,
            typeof(CliApplication).Assembly.Location,
            cancellationToken).ConfigureAwait(false);
        if (!provenanceResult.IsSuccess)
        {
            return ConvertFailure<GitProvenance, string>(provenanceResult);
        }

        var provenance = provenanceResult.Value!;
        var runRoot = CreateRunRoot(
            context.Environment.ArtifactsDirectory,
            "tests",
            context.Metadata.StaticId);
        var resultsRoot = Path.Combine(runRoot, "automated-test-results");
        var testRunner = new AutomatedTestRunner(
            services.ProcessRunner,
            context.Environment.OniManagedAssemblyDirectory,
            provenance.WorktreeRoot, pythonPath);
        var testResult = await testRunner.RunAsync(
            context.Profile,
            resultsRoot,
            cancellationToken).ConfigureAwait(false);
        return testResult.IsSuccess
            ? Success(resultsRoot)
            : new OperationResult<string>(
                null,
                testResult.Diagnostics,
                testResult.ExitCode);
    }

    private static async Task<OperationResult<PreparedReleaseCandidate>> PrepareReleaseAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        string? pythonPath,
        CancellationToken cancellationToken)
    {
        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, PreparedReleaseCandidate>(contextResult);
        }

        var context = contextResult.Value!;
        var retail = await SelectRetailReleaseInputsAsync(context, cancellationToken).ConfigureAwait(false);
        if (!retail.IsSuccess) return ConvertFailure<RetailReleaseInputs, PreparedReleaseCandidate>(retail);
        var pipelineExecutablePath = typeof(CliApplication).Assembly.Location;
        var provenanceResult = await services.GitRepositoryInspector.InspectAsync(
            context.Profile,
            pipelineExecutablePath,
            cancellationToken, retail.Value?.Paths).ConfigureAwait(false);
        if (!provenanceResult.IsSuccess)
        {
            return ConvertFailure<GitProvenance, PreparedReleaseCandidate>(
                provenanceResult);
        }

        var provenance = provenanceResult.Value!;
        if (!provenance.IsClean)
        {
            var dirtyPaths = string.Join(
                ", ",
                provenance.DirtyPaths.Select(path => $"'{path}'"));
            return new OperationResult<PreparedReleaseCandidate>(
                null,
                [DiagnosticCatalog.DirtyReleaseInput(
                    $"Dirty contributing paths: {dirtyPaths}.")],
                PipelineExitCode.ReleaseNotReady);
        }

        return await services.ReleaseCandidatePreparer.PrepareAsync(
            new ReleasePreparationRequest(
                context.Profile,
                context.Metadata,
                context.Environment,
                provenance,
                pipelineExecutablePath,
                TryReadGameBuildMetadata(context.Environment.GameDirectory))
            {
                PythonExecutablePath = pythonPath,
                RetailInputs = retail.Value
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<OperationResult<RetailReleaseInputs>> SelectRetailReleaseInputsAsync(
        ReadOnlyContext context, CancellationToken token)
    {
        if (!RetailReleaseInputs.IsRequired(context.Profile)) return new(null, [], PipelineExitCode.Success);
        var root = GitWorktreeLocator.RequireRoot(context.Profile.ModRoot);
        if (!root.IsSuccess) return ConvertFailure<string, RetailReleaseInputs>(root);
        return await RetailReleaseInputs.SelectAsync(context.Profile, context.Metadata, root.Value!, token).ConfigureAwait(false);
    }

    private static async Task<OperationResult<ModInstallationResult>> InstallAsync(
        PipelineServices services,
        string? modPath,
        string? candidateDirectory,
        string? buildResultPath,
        InstallTarget target,
        EnvironmentDiscoveryRequest environmentRequest,
        CancellationToken cancellationToken)
    {
        if (candidateDirectory is not null)
        {
            var resolvedCandidateDirectory = Path.GetFullPath(candidateDirectory);
            var environmentResult = await DiscoverEnvironmentAsync(
                services,
                resolvedCandidateDirectory,
                environmentRequest,
                cancellationToken).ConfigureAwait(false);
            if (!environmentResult.IsSuccess)
            {
                return ConvertFailure<PipelineEnvironment, ModInstallationResult>(
                    environmentResult);
            }

            return await services.ModInstaller.InstallCandidateAsync(
                resolvedCandidateDirectory,
                target,
                environmentResult.Value!,
                cancellationToken).ConfigureAwait(false);
        }

        var contextResult = await ResolveReadOnlyContextAsync(
            services,
            modPath!,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!contextResult.IsSuccess)
        {
            return ConvertFailure<ReadOnlyContext, ModInstallationResult>(contextResult);
        }

        var context = contextResult.Value!;
        return await services.ModInstaller.InstallBuildAsync(
            context.Profile,
            context.Metadata,
            Path.GetFullPath(buildResultPath!),
            target,
            context.Environment,
            cancellationToken).ConfigureAwait(false);
    }

    private static InstallTarget ParseInstallTarget(string value) =>
        value switch
        {
            "dev" => InstallTarget.Dev,
            "local" => InstallTarget.Local,
            _ => throw new InvalidOperationException(
                "The validated installation target was not canonical.")
        };

    private static void AddExplicitPathValidator(Option<string?> option)
    {
        option.Validators.Add(result =>
        {
            var value = result.GetValueOrDefault<string?>();
            if (value is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                result.AddError($"Option '{option.Name}' requires a nonempty path.");
                return;
            }

            try
            {
                _ = Path.GetFullPath(value);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException)
            {
                result.AddError(
                    $"Option '{option.Name}' requires a valid path: {exception.Message}");
            }
        });
    }

    private static async Task<OperationResult<ReadOnlyContext>> ResolveReadOnlyContextAsync(
        PipelineServices services,
        string modPath,
        EnvironmentDiscoveryRequest environmentRequest,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var profilePathResult = services.ProfileLocator.Locate(modPath);
        if (!profilePathResult.IsSuccess)
        {
            return ConvertFailure<string, ReadOnlyContext>(profilePathResult);
        }

        var profileResult = services.ProfileLoader.Load(profilePathResult.Value!);
        if (!profileResult.IsSuccess)
        {
            return ConvertFailure<ModProfile, ReadOnlyContext>(profileResult);
        }

        var profile = profileResult.Value!;
        var metadataResult = services.MetadataReader.Read(profile);
        if (!metadataResult.IsSuccess)
        {
            return ConvertFailure<OniMetadata, ReadOnlyContext>(metadataResult);
        }

        var metadata = metadataResult.Value!;
        var validationResult = services.ProfileValidator.Validate(profile, metadata);
        if (!validationResult.IsSuccess)
        {
            return ConvertFailure<ModProfile, ReadOnlyContext>(validationResult);
        }

        var environmentResult = await DiscoverEnvironmentAsync(
            services,
            profile.ModRoot,
            environmentRequest,
            cancellationToken).ConfigureAwait(false);
        if (!environmentResult.IsSuccess)
        {
            return ConvertFailure<PipelineEnvironment, ReadOnlyContext>(environmentResult);
        }

        return Success(new ReadOnlyContext(
            profile,
            metadata,
            environmentResult.Value!));
    }

    /// <summary>Keep deferred service creation failures on the pipeline's startup diagnostic path.</summary>
    private static async Task<OperationResult<PipelineEnvironment>> DiscoverEnvironmentAsync(
        PipelineServices services,
        string contextDirectory,
        EnvironmentDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        EnvironmentDiscoveryService discovery;
        try
        {
            // System.CommandLine handles exceptions inside actions before InvokeAsync can classify them.
            discovery = services.EnvironmentDiscovery.Value;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return UnexpectedFailure<PipelineEnvironment>(exception);
        }

        return await discovery.DiscoverAsync(contextDirectory, request, cancellationToken).ConfigureAwait(false);
    }

    private static string? TryReadGameBuildMetadata(string gameDirectory)
    {
        var candidates = new[]
        {
            Path.Combine(gameDirectory, "build.json"),
            Path.Combine(gameDirectory, "OxygenNotIncluded_Data", "build.json"),
            Path.Combine(
                gameDirectory,
                "OxygenNotIncluded_Data",
                "StreamingAssets",
                "build.json"),
            Path.Combine(
                gameDirectory,
                "OxygenNotIncluded.app",
                "Contents",
                "Resources",
                "Data",
                "StreamingAssets",
                "build.json")
        };

        foreach (var path in candidates)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > MaximumGameBuildMetadataBytes)
                {
                    continue;
                }

                var metadata = File.ReadAllText(path).Trim();
                if (metadata.Length > 0)
                {
                    return metadata;
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Game build metadata is optional diagnostic information.
            }
        }

        return null;
    }

    private static bool IsUploaderPresent(string gameDirectory) =>
        File.Exists(Path.Combine(gameDirectory, "OniUploader64.exe")) ||
        File.Exists(Path.Combine(gameDirectory, "OniUploader.exe")) ||
        Directory.Exists(Path.Combine(gameDirectory, "OniUploader.app"));

    private static string CreateRunRoot(
        string artifactsDirectory,
        string category,
        string staticId)
    {
        var runId = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffffffZ}-{Guid.NewGuid():N}";
        return Path.GetFullPath(Path.Combine(
            artifactsDirectory,
            category,
            staticId,
            runId));
    }

    /// <summary>Classify unexpected startup failures consistently for eager and deferred services.</summary>
    private static OperationResult<T> UnexpectedFailure<T>(Exception exception) =>
        new(default, [DiagnosticCatalog.UnexpectedFailure(exception)], PipelineExitCode.InternalFailure);

    private static OperationResult<T> Success<T>(T value) =>
        new(value, [], PipelineExitCode.Success);

    private static OperationResult<TOutput> ConvertFailure<TInput, TOutput>(
        OperationResult<TInput> result) =>
        new(default, result.Diagnostics, result.ExitCode);

    private sealed record ReadOnlyContext(
        ModProfile Profile,
        OniMetadata Metadata,
        PipelineEnvironment Environment);
}

internal sealed record DiagnoseReport(
    string DotnetSdkVersion,
    string OperatingSystem,
    string Architecture,
    string? WorktreeRoot,
    string ModRoot,
    string GameDirectory,
    string OniManagedAssemblyDirectory,
    string UserDataDirectory,
    string DevelopmentModsDirectory,
    string LocalModsDirectory,
    string ArtifactsDirectory,
    string? GameBuildMetadata,
    bool UploaderPresent) : IFormattable
{
    public override string ToString() =>
        ToString(null, CultureInfo.InvariantCulture);

    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Join(
            Environment.NewLine,
            [
                $".NET SDK version: {DotnetSdkVersion}",
                $"Host operating system: {OperatingSystem}",
                $"Host architecture: {Architecture}",
                $"Git worktree root: {WorktreeRoot ?? "<unavailable>"}",
                $"Mod root: {ModRoot}",
                $"ONI game directory: {GameDirectory}",
                $"ONI managed-assembly directory: {OniManagedAssemblyDirectory}",
                $"ONI user-data directory: {UserDataDirectory}",
                $"ONI Dev mods directory: {DevelopmentModsDirectory}",
                $"ONI Local mods directory: {LocalModsDirectory}",
                $"Pipeline artifacts directory: {ArtifactsDirectory}",
                $"ONI game build metadata: {GameBuildMetadata ?? "<unavailable>"}",
                $"ONI Uploader present: {UploaderPresent.ToString().ToLowerInvariant()}"
            ]);
}

internal sealed record ValidationReport(
    bool ReleaseValidation,
    bool SourceClean,
    string? WorktreeRoot,
    string? Commit,
    string ModRoot,
    string StaticId,
    string Version,
    string DotnetSdkVersion) : IFormattable
{
    public JsonElement? Catalogs { get; init; }
    public override string ToString() =>
        ToString(null, CultureInfo.InvariantCulture);

    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Join(
            Environment.NewLine,
            [
                "Profile valid: true",
                "Environment valid: true",
                $"Release validation: {ReleaseValidation.ToString().ToLowerInvariant()}",
                $"Source clean: {SourceClean.ToString().ToLowerInvariant()}",
                $"Worktree root: {WorktreeRoot ?? "<unavailable>"}",
                $"Commit: {Commit ?? "<unavailable>"}",
                $"Mod root: {ModRoot}",
                $"Static ID: {StaticId}",
                $"Version: {Version}",
                $".NET SDK: {DotnetSdkVersion}",
                Catalogs is { } catalogs ? $"Catalogs valid: {catalogs.GetProperty("keyCount").GetInt32()} keys; {catalogs.GetProperty("localeCount").GetInt32()} locales" : "Catalogs: not declared"
            ]);
}
