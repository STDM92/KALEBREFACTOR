namespace KALEB.RobotController.RobotAdapters.UR20;

public readonly struct UrTcpPoseMm
{
    public readonly double X, Y, Z; // mm
    public readonly double Rx, Ry, Rz; // radians

    public UrTcpPoseMm(double x, double y, double z, double rx, double ry, double rz)
    {
        X = x;
        Y = y;
        Z = z;
        Rx = rx;
        Ry = ry;
        Rz = rz;
    }
}

public readonly struct UrJointsRad
{
    public readonly double J0, J1, J2, J3, J4, J5;

    public UrJointsRad(double j0, double j1, double j2, double j3, double j4, double j5)
    {
        J0 = j0;
        J1 = j1;
        J2 = j2;
        J3 = j3;
        J4 = j4;
        J5 = j5;
    }
}

public enum UrRobotMode
{
    DISCONNECTED = 0,
    CONFIRM_SAFETY = 1,
    BOOTING = 2,
    POWER_OFF = 3,
    POWER_ON = 4,
    IDLE = 5,
    BACKDRIVE = 6,
    RUNNING = 7,
    UPDATING = 8,
    POWERING_OFF = 9,
    ARM_BOOTING = 10,
    ARM_UPDATING = 11
}

public enum UrSafetyMode
{
    Unknown = 0,
}

public enum UrSafetyStatus
{
    Unknown = 0,
    NORMAL = 1,
    REDUCED = 2,
    PROTECTIVE_STOP = 3,
    RECOVERY = 4,
    SAFEGUARD_STOP = 5,
    SYSTEM_EMERGENCY_STOP = 6,
    ROBOT_EMERGENCY_STOP = 7,
    VIOLATION = 8,
    FAULT = 9,
    AUTOMATIC_MODE_SAFEGUARD_STOP = 12,
    SYSTEM_THREE_POSITION_ENABLING_STOP = 13,
    TP_THREE_POSITION_ENABLING_STOP = 14,
    IMMI_EMERGENCY_STOP = 15,
    IMMI_SAFEGUARD_STOP = 16,
    PROFISAFE_WAITING_FOR_PARAMETERS = 17,
    PROFISAFE_AUTOMATIC_MODE_SAFEGUARD_STOP = 18,
    PROFISAFE_SAFEGUARD_STOP = 19,
    PROFISAFE_EMERGENCY_STOP = 20,
    SAFETY_API_SAFEGUARD_STOP = 22
}


public sealed class UrStateSnapshot
{
    // Connection & timing
    public bool Connected { get; internal set; }
    public DateTimeOffset TimestampUtc { get; internal set; }
    public long Sequence { get; internal set; }

    // Modes and raw values
    public int RobotModeRaw { get; internal set; }
    public UrRobotMode RobotMode { get; internal set; }
    public int SafetyModeRaw { get; internal set; }
    public UrSafetyMode SafetyMode { get; internal set; }
    public int RuntimeStateRaw { get; internal set; }
    public int SafetyStatusRaw { get; internal set; }
    public UrSafetyStatus SafetyStatus { get; internal set; }


    public uint RobotStatusBits { get; internal set; }
    public uint SafetyStatusBits { get; internal set; }

    // Derived flags (keep for API compatibility where used by UI)
    public bool PowerOn { get; internal set; }
    public bool EmergencyStop { get; internal set; }
    public bool ProtectiveStop { get; internal set; }
    public bool ProgramRunning { get; internal set; }


    public double TcpFX { get; internal set; } // Newton
    public double TcpFY { get; internal set; }
    public double TcpFZ { get; internal set; }
    public double TcpFRx { get; internal set; } // Nm
    public double TcpFRy { get; internal set; }
    public double TcpFRz { get; internal set; }

    // Fixed fields to avoid per-frame array allocations
    public double J0 { get; internal set; }
    public double J1 { get; internal set; }
    public double J2 { get; internal set; }
    public double J3 { get; internal set; }
    public double J4 { get; internal set; }
    public double J5 { get; internal set; }

    public double TcpX { get; internal set; } //Force in Nm
    public double TcpY { get; internal set; }
    public double TcpZ { get; internal set; }
    public double TcpRx { get; internal set; }//Torque in Nm
    public double TcpRy { get; internal set; }
    public double TcpRz { get; internal set; }

    // Back-compat properties (cloned on access to prevent external mutation)

    public double[] TcpPoseM_RxRyRz
    {
        get => new[] { TcpX, TcpY, TcpZ, TcpRx, TcpRy, TcpRz };
        internal set
        {
            if (value is { Length: >= 6 })
            {
                TcpX = value[0]; TcpY = value[1]; TcpZ = value[2]; TcpRx = value[3]; TcpRy = value[4]; TcpRz = value[5];
            }
        }
    }



    public double[] TcpForce
    {
        get => new[] { TcpFX, TcpFY, TcpFZ, TcpFRx, TcpFRy, TcpFRz };
        internal set
        {
            if (value is { Length: >= 6 })
            {
                TcpFX = value[0]; TcpFY = value[1]; TcpFZ = value[2]; TcpFRx = value[3]; TcpFRy = value[4]; TcpFRz = value[5];
            }
        }
    }

    public double[] JointsRad
    {
        get => new[] { J0, J1, J2, J3, J4, J5 };
        internal set
        {
            if (value is { Length: >= 6 })
            {
                J0 = value[0]; J1 = value[1]; J2 = value[2]; J3 = value[3]; J4 = value[4]; J5 = value[5];
            }
        }
    }
}

// Higher-level event args
public readonly record struct ConnectionChangedEventArgs(bool Connected, DateTimeOffset TimestampUtc, long Sequence);
public readonly record struct RobotModeChangedEventArgs(UrRobotMode OldMode, UrRobotMode NewMode, DateTimeOffset TimestampUtc, long Sequence);
public readonly record struct SafetyModeChangedEventArgs(int OldMode, int NewMode, DateTimeOffset TimestampUtc, long Sequence);
public readonly record struct StatusBitsChangedEventArgs(uint OldRobotBits, uint NewRobotBits, uint OldSafetyBits, uint NewSafetyBits, DateTimeOffset TimestampUtc, long Sequence);
