using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Tests.Fakes;
using NumberingPlugin.UI.ViewModels;
using NumberingPlugin.UI.Views;
using NumberingPlugin.UI.Views.Controls;

namespace NumberingPlugin.Tests.UI;

public sealed class WindowBindingsTests
{
    [Fact]
    public async Task MainWindowAndSummaryWindow_RenderVisualTreeWithoutWpfBindingErrors()
    {
        var gateway = new FakeRevitDocumentGateway();
        gateway.ElementsByCategory["Doors"] = new List<ElementSnapshot>
        {
            new(1, "Дверь 1", 10, "Эт1", 0, "", new Point3D(0, 1000, 0), false),
            new(2, "Дверь 2", 10, "Эт1", 0, "Д-Эт1-002", new Point3D(1000, 1000, 0), false)
        };
        gateway.SimulatedApplySkips.Add(new SkippedElementInfo(2, "Дверь 2", "Занята"));
        gateway.SimulatedWarnings.Add("Повтор значения параметра");

        var sorter = new RowClusterSpatialSorter();
        var parser = new NumberingTemplateParser();
        var logger = new FakeAppLogger();
        var vm = new MainViewModel(
            new NumberingApplicationService(gateway, parser, new NumberingPlanner(sorter), logger),
            new NumberingSettingsService(new FakeCategoryRegistry(), new InMemorySettingsRepository(), parser),
            new ViewportPreviewApplicationService(
                new ViewportPreviewBuilder(sorter),
                new FakeViewportPreviewService(),
                logger),
            new FakeDocumentEventsSource(),
            debounceMs: 0);

        try
        {
            await vm.InitializeAsync();
            vm.ViewportPreview.IsEnabled = true;
            await vm.ApplyCommand.ExecuteAsync(null);

            Exception? threadException = null;
            var bindingErrors = new List<string>();
            int discoveredControls = 0;

            var thread = new Thread(() =>
            {
                var listener = new BindingErrorTraceListener(bindingErrors);
                PresentationTraceSources.Refresh();
                var bindingSource = PresentationTraceSources.DataBindingSource;
                SourceLevels previousLevel = bindingSource.Switch.Level;
                bindingSource.Switch.Level = SourceLevels.Error;
                bindingSource.Listeners.Add(listener);

                MainWindow? mainWindow = null;
                ApplySummaryWindow? summaryWindow = null;

                try
                {
                    if (System.Windows.Application.Current is null)
                    {
                        _ = new System.Windows.Application
                        {
                            ShutdownMode = ShutdownMode.OnExplicitShutdown
                        };
                    }

                    mainWindow = new MainWindow(vm)
                    {
                        ShowActivated = false,
                        ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -32000,
                        Top = -32000,
                        AllowClose = true
                    };
                    mainWindow.Show();
                    mainWindow.UpdateLayout();

                    discoveredControls = CountChildControls(mainWindow);

                    var applyResult = new ApplyResult(
                        Succeeded: true,
                        AbortReason: null,
                        UpdatedCount: 1,
                        UnchangedCount: 0,
                        Skipped: new[] { new SkippedElementInfo(2, "Дверь 2", "Занята") },
                        SuppressedWarnings: new[] { "Повтор значения параметра" },
                        ElapsedMs: 12);

                    summaryWindow = new ApplySummaryWindow(applyResult)
                    {
                        ShowActivated = false,
                        ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -32000,
                        Top = -32000
                    };
                    summaryWindow.Show();
                    summaryWindow.UpdateLayout();
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
                finally
                {
                    summaryWindow?.Close();
                    mainWindow?.Close();
                    bindingSource.Listeners.Remove(listener);
                    bindingSource.Switch.Level = previousLevel;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            Assert.Null(threadException);
            Assert.Equal(5, discoveredControls);
            Assert.Empty(bindingErrors);
        }
        finally
        {
            vm.Dispose();
        }
    }

    private static int CountChildControls(DependencyObject root)
    {
        int count = 0;
        if (root is DocumentHeaderBar
            or TemplateSettingsCard
            or ScopeSearchBar
            or ElementsPreviewGrid
            or FooterStatusBar)
        {
            count++;
        }

        int childrenCount = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < childrenCount; i++)
        {
            count += CountChildControls(VisualTreeHelper.GetChild(root, i));
        }

        return count;
    }

    private sealed class BindingErrorTraceListener : TraceListener
    {
        private readonly List<string> _errors;

        public BindingErrorTraceListener(List<string> errors)
        {
            _errors = errors;
        }

        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _errors.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _errors.Add(message);
            }
        }
    }
}
