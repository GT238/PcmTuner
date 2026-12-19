using PcmHacking;

namespace PcmSuite.Tune.Live
{
    public enum LiveInterfaceKind
    {
        /// <summary>A J2534 pass-through driver installed on this computer.</summary>
        J2534,

        /// <summary>A serial (USB) interface; the kind of adapter is detected when it is opened.</summary>
        Serial,
    }

    /// <summary>An interface the Live page can offer: what to show, and what to open.</summary>
    public sealed record LiveInterface(LiveInterfaceKind Kind, string Name, string Display)
    {
        public override string ToString() => this.Display;
    }

    /// <summary>One value from the PCM.</summary>
    public sealed record LiveReading(string Id, string Name, string Units, string Text, double Number);

    /// <summary>A parameter the connected PCM can report, and whether it is being logged.</summary>
    public sealed class LiveParameter
    {
        internal LiveParameter(Parameter parameter)
        {
            this.Parameter = parameter;
            this.Conversions = parameter.Conversions?.ToList() ?? new List<Conversion>();
            this.UnitOptions = this.Conversions.Select(c => c.Units).ToList();
            this.SelectedUnit = this.UnitOptions.FirstOrDefault() ?? string.Empty;
        }

        internal Parameter Parameter { get; }

        internal List<Conversion> Conversions { get; }

        public string Id => this.Parameter.Id;

        public string Name => this.Parameter.Name;

        public IReadOnlyList<string> UnitOptions { get; }

        public bool Enabled { get; set; }

        public string SelectedUnit { get; set; }

        internal LogColumn? ToColumn()
        {
            Conversion? conversion = this.Conversions.FirstOrDefault(c => c.Units == this.SelectedUnit) ?? this.Conversions.FirstOrDefault();
            return conversion == null ? null : new LogColumn(this.Parameter, conversion, false);
        }
    }

    /// <summary>
    /// A connection to a PCM for reading live values, and recording them to a log file the Tuner can open.
    /// This is the only place in the Tuner that talks to a PCM, and it only reads: nothing here writes to one.
    /// </summary>
    /// <remarks>
    /// It wraps PCM Hammer's logging engine (the same one PcmLogger uses), so the Tuner's screens never see its connection,
    /// protocol or device classes. Events arrive on background threads; the screen marshals them to its own thread.
    /// </remarks>
    public sealed class LiveSession : IDisposable
    {
        /// <summary>Opens the device for an interface. Replaceable, so tests can use a simulated PCM.</summary>
        internal delegate Task<Device?> DeviceOpener(LiveInterface choice, ILogger logger);

        private readonly string dataFolder;
        private readonly DeviceOpener opener;
        private readonly LiveLogger logger;
        private readonly List<LiveParameter> parameters = new();
        private Device? device;
        private Vehicle? vehicle;
        private LoggingController? controller;
        private ParameterDatabase? database;
        private uint osId;

        public LiveSession(string? dataFolder = null)
            : this(dataFolder, DefaultOpenAsync)
        {
        }

        internal LiveSession(string? dataFolder, DeviceOpener opener)
        {
            this.dataFolder = dataFolder ?? DefaultDataFolder;
            this.opener = opener;
            this.logger = new LiveLogger(message => this.Status?.Invoke(message), message => this.Debug?.Invoke(message));
        }

        /// <summary>True where the Tuner has the device layer it needs to reach a PCM (Windows, for now).</summary>
        public static bool IsSupported =>
#if PCM_DEVICES
            true;
#else
            false;
#endif

        /// <summary>The parameter definitions and starting profile, shipped beside the program.</summary>
        public static string DefaultDataFolder => Path.Combine(AppContext.BaseDirectory, "LiveData");

        /// <summary>A plain message for the status line.</summary>
        public event Action<string>? Status;

        /// <summary>A technical message for the debug list.</summary>
        public event Action<string>? Debug;

        /// <summary>One row of values from the PCM.</summary>
        public event Action<IReadOnlyList<LiveReading>>? Reading;

        /// <summary>Connected, logging or recording changed.</summary>
        public event Action? StateChanged;

        public bool IsConnected { get; private set; }

        public bool IsLogging { get; private set; }

        public bool IsRecording => this.controller?.IsRecording == true;

        public uint OsId => this.osId;

        public string DeviceName { get; private set; } = string.Empty;

        public string? RecordingPath { get; private set; }

        public IReadOnlyList<LiveParameter> Parameters => this.parameters;

        /// <summary>The interfaces on this computer: installed J2534 drivers, then serial ports.</summary>
        public static IReadOnlyList<LiveInterface> FindInterfaces()
        {
            List<LiveInterface> found = new();
#if PCM_DEVICES
            LiveLogger quiet = new(_ => { }, _ => { });
            try
            {
                foreach (J2534DotNet.J2534Device j in J2534DeviceFinder.FindInstalledJ2534DLLs(quiet))
                {
                    found.Add(new LiveInterface(LiveInterfaceKind.J2534, j.Name, "J2534: " + j.Name));
                }
            }
            catch
            {
                // No J2534 drivers, or the registry could not be read: the serial ports are still offered.
            }

            try
            {
                foreach (SerialPortInfo p in PortDiscovery.GetPorts(quiet))
                {
                    if (!string.IsNullOrEmpty(p.PortName))
                    {
                        found.Add(new LiveInterface(LiveInterfaceKind.Serial, p.PortName!, "Serial: " + p.PortName + (string.IsNullOrWhiteSpace(p.Name) ? string.Empty : " (" + p.Name + ")")));
                    }
                }
            }
            catch
            {
            }
#endif
            return found;
        }

        private static async Task<Device?> DefaultOpenAsync(LiveInterface choice, ILogger logger)
        {
#if PCM_DEVICES
            return choice.Kind == LiveInterfaceKind.J2534
                ? DeviceFactory.CreateJ2534Device(choice.Name, logger)
                : await DeviceFactory.AutoDetectSerialDevice(choice.Name, logger);
#else
            await Task.CompletedTask;
            return null;
#endif
        }

        /// <summary>Open the interface, find out which PCM is on the other end, and list what it can report. False (with a status message) when it cannot.</summary>
        public async Task<bool> ConnectAsync(LiveInterface choice)
        {
            if (this.IsConnected)
            {
                return true;
            }

            try
            {
                this.Status?.Invoke("Opening " + choice.Display + "...");
                this.device = await this.opener(choice, this.logger);
                if (this.device == null)
                {
                    this.Status?.Invoke("Could not open " + choice.Display + ".");
                    return false;
                }

                if (!await this.device.Initialize())
                {
                    this.Status?.Invoke("Could not initialize " + this.device.GetDeviceType() + ".");
                    this.ReleaseDevice();
                    return false;
                }

                Protocol protocol = new();
                ToolPresentNotifier notifier = new(this.device, protocol, this.logger);
                this.vehicle = new Vehicle(this.device, protocol, this.logger, notifier, string.Empty);

                Response<uint> os = await this.vehicle.QueryOperatingSystemId(CancellationToken.None);
                if (os.Status != ResponseStatus.Success)
                {
                    this.Status?.Invoke("Connected to " + this.device.GetDeviceType() + ", but the PCM did not answer. Check the ignition is on and the cable is in the OBD port.");
                    this.ReleaseDevice();
                    return false;
                }

                this.osId = os.Value;
                this.DeviceName = this.device.GetDeviceType();

                this.database = new ParameterDatabase(this.dataFolder);
                this.database.LoadDatabase();

                this.parameters.Clear();
                foreach (Parameter p in this.database.ListParametersBySupportedOs(this.osId).OrderBy(p => p.Name))
                {
                    this.parameters.Add(new LiveParameter(p));
                }

                this.LoadStartingProfile();
                this.IsConnected = true;
                this.Status?.Invoke($"Connected: {this.DeviceName}, operating system {this.osId}. {this.parameters.Count} values can be read.");
                this.StateChanged?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                this.Status?.Invoke("Could not connect: " + ex.Message);
                this.ReleaseDevice();
                return false;
            }
        }

        /// <summary>Stop logging and let go of the interface.</summary>
        public async Task DisconnectAsync()
        {
            await this.StopAsync();
            this.ReleaseDevice();
            this.parameters.Clear();
            this.database = null;
            this.IsConnected = false;
            this.Status?.Invoke("Disconnected.");
            this.StateChanged?.Invoke();
        }

        private void ReleaseDevice()
        {
            try
            {
                this.device?.Dispose();
            }
            catch
            {
                // The interface is being let go regardless.
            }

            this.device = null;
            this.vehicle = null;
        }

        /// <summary>Switch on the parameters a profile file names (a PcmLogger .LogProfile), with its units.</summary>
        public bool UseProfile(string path)
        {
            if (this.database == null)
            {
                return false;
            }

            try
            {
                LogProfile profile = new LogProfileReader(this.database, this.osId, this.logger).Read(path);
                foreach (LiveParameter p in this.parameters)
                {
                    p.Enabled = false;
                }

                foreach (LogColumn column in profile.Columns)
                {
                    LiveParameter? p = this.parameters.FirstOrDefault(x => x.Id == column.Parameter.Id);
                    if (p != null)
                    {
                        p.SelectedUnit = column.Conversion.Units;
                        p.Enabled = true;
                    }
                }

                this.ParametersChanged();
                return true;
            }
            catch (Exception ex)
            {
                this.Debug?.Invoke("Profile not loaded: " + ex.Message);
                return false;
            }
        }

        private void LoadStartingProfile()
        {
            string path = Path.Combine(this.dataFolder, "Overview.LogProfile");
            if (File.Exists(path))
            {
                this.UseProfile(path);
            }
        }

        /// <summary>Tell the running log that the chosen parameters or units changed, so it reopens with the new set.</summary>
        public void ParametersChanged()
        {
            if (this.controller is { IsRunning: true } && this.IsLogging)
            {
                List<LogColumn> columns = this.SelectedColumns();
                if (columns.Count > 0)
                {
                    this.controller.Reconfigure(columns);
                }
            }
        }

        private List<LogColumn> SelectedColumns() =>
            this.parameters.Where(p => p.Enabled).Select(p => p.ToColumn()).Where(c => c != null).Select(c => c!).ToList();

        /// <summary>Begin reading the chosen parameters. False when nothing is chosen or there is no connection.</summary>
        public bool Start()
        {
            if (this.vehicle == null || this.IsLogging)
            {
                return false;
            }

            List<LogColumn> columns = this.SelectedColumns();
            if (columns.Count == 0)
            {
                this.Status?.Invoke("Choose at least one value to read first.");
                return false;
            }

            this.controller = new LoggingController(this.vehicle, this.osId, this.logger);
            this.controller.RowAvailable += this.OnRow;
            this.controller.Stopped += () =>
            {
                this.IsLogging = false;
                this.StateChanged?.Invoke();
            };
            this.controller.Failed += ex => this.Status?.Invoke("Reading stopped: " + ex.Message);
            this.controller.RecordingStarted += path =>
            {
                this.RecordingPath = path;
                this.Status?.Invoke("Recording to " + path);
                this.StateChanged?.Invoke();
            };
            this.controller.RecordingStopped += rows =>
            {
                this.Status?.Invoke($"Recording stopped: {rows} rows saved.");
                this.StateChanged?.Invoke();
            };
            this.controller.Reconfigured += count => this.Status?.Invoke($"Reading {count} values.");

            this.controller.Start(columns);
            this.IsLogging = true;
            this.Status?.Invoke("Reading...");
            this.StateChanged?.Invoke();
            return true;
        }

        private void OnRow(IReadOnlyList<LogRowElement> row) =>
            this.Reading?.Invoke(row.Select(e => new LiveReading(e.ParameterId, e.ParameterName, e.Units, e.ValueAsString, e.ValueAsNumber)).ToList());

        /// <summary>Stop reading (and recording, if it is on).</summary>
        public async Task StopAsync()
        {
            LoggingController? c = this.controller;
            if (c != null)
            {
                this.controller = null;
                c.RowAvailable -= this.OnRow;
                await c.StopAsync();
            }

            if (this.IsLogging)
            {
                this.IsLogging = false;
                this.Status?.Invoke("Stopped.");
                this.StateChanged?.Invoke();
            }
        }

        /// <summary>Start saving the values to a new CSV file in a folder (the project's logs folder); the Tuner opens these files. Returns the file's path.</summary>
        public async Task<string?> StartRecordingAsync(string folder)
        {
            if (this.controller == null || !this.IsLogging || this.controller.IsRecording)
            {
                return null;
            }

            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "PcmLog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            await this.controller.StartRecordingAsync(path);
            return path;
        }

        /// <summary>Stop saving. Reading continues.</summary>
        public void StopRecording() => this.controller?.StopRecording();

        public void Dispose()
        {
            try
            {
                this.StopAsync().GetAwaiter().GetResult();
            }
            catch
            {
            }

            this.ReleaseDevice();
        }
    }
}
