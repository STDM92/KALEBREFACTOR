namespace KALEB.RobotController.RobotAdapters.UR20;

internal sealed class UrRtdeRecipeSelection
{
    // --- Core (default true) ---
    public bool ActualQ { get; init; } = true;
    public bool ActualTcpPose { get; init; } = true;
    public bool RobotMode { get; init; } = true;
    public bool SafetyMode { get; init; } = true;
    public bool SafetyStatus { get; init; } = true; // include as per latest requirement
    public bool RuntimeState { get; init; } = true;
    public bool RobotStatusBits { get; init; } = true;
    public bool SafetyStatusBits { get; init; } = true;

    // --- Joint & Actuators (default false) ---
    public bool TargetQ { get; init; }
    public bool TargetQd { get; init; }
    public bool TargetQdd { get; init; }
    public bool TargetCurrent { get; init; }
    public bool TargetMoment { get; init; }
    public bool ActualQd { get; init; }
    public bool ActualCurrent { get; init; }
    public bool ActualCurrentWindow { get; init; }
    public bool ActualCurrentAsTorque { get; init; }
    public bool JointControlOutput { get; init; }
    public bool JointTemperatures { get; init; }
    public bool JointMode { get; init; }
    public bool ActualJointVoltage { get; init; }

    // --- TCP & Dynamics ---
    public bool Timestamp { get; init; }
    public bool ActualTcpSpeed { get; init; }
    public bool ActualTcpForce { get; init; } = true;
    public bool TargetTcpPose { get; init; }
    public bool TargetTcpSpeed { get; init; }
    public bool TcpOffset { get; init; }
    public bool ActualTcpAcceleration { get; init; }
    public bool TargetTcpAcceleration { get; init; }
    public bool ActualToolAccelerometer { get; init; }
    public bool SpeedScaling { get; init; }
    public bool TargetSpeedFraction { get; init; }
    public bool ActualMomentum { get; init; }
    public bool ElbowPosition { get; init; }
    public bool ElbowVelocity { get; init; }
    public bool TcpForceScalar { get; init; }
    public bool JointPositionDeviationRatio { get; init; }
    public bool CollisionDetectionRatio { get; init; }
    public bool FtRawWrench { get; init; }
    public bool WrenchCalcFromCurrents { get; init; }
    public bool Payload { get; init; }
    public bool PayloadCog { get; init; }
    public bool PayloadInertia { get; init; }
    public bool TargetGravity { get; init; }
    public bool TargetBaseAcceleration { get; init; }

    // --- Power & Time ---
    public bool ActualExecutionTime { get; init; }
    public bool TargetExecutionTime { get; init; }
    public bool ActualMainVoltage { get; init; }
    public bool ActualRobotVoltage { get; init; }
    public bool ActualRobotCurrent { get; init; }
    public bool IoCurrent { get; init; }
    public bool ActualRobotEnergyConsumed { get; init; }
    public bool ActualRobotBrakingEnergyDissipated { get; init; }
    public bool Encoder0Raw { get; init; }
    public bool Encoder1Raw { get; init; }
    public bool ScriptControlLine { get; init; }
    public bool TimeScaleSource { get; init; }

    // --- IO (Robot -> PC) ---
    public bool ActualDigitalInputBits { get; init; }
    public bool ActualConfigurableDigitalInputBits { get; init; }
    public bool ActualDigitalOutputBits { get; init; }
    public bool ActualConfigurableDigitalOutputBits { get; init; }
    public bool AnalogIoTypes { get; init; }
    public bool StandardAnalogInput0 { get; init; }
    public bool StandardAnalogInput1 { get; init; }
    public bool StandardAnalogOutput0 { get; init; }
    public bool StandardAnalogOutput1 { get; init; }
    public bool InputBitRegisters0To31 { get; init; }
    public bool InputBitRegisters32To63 { get; init; }
    public bool OutputBitRegisters0To31 { get; init; }
    public bool OutputBitRegisters32To63 { get; init; }
    public bool Euromap67InputBits { get; init; }
    public bool Euromap67OutputBits { get; init; }
    public bool Euromap67_24V_Voltage { get; init; }
    public bool Euromap67_24V_Current { get; init; }

    // --- Tool ---
    public bool ToolMode { get; init; }
    public bool ToolAnalogInputTypes { get; init; }
    public bool ToolAnalogInput0 { get; init; }
    public bool ToolAnalogInput1 { get; init; }
    public bool ToolOutputVoltage { get; init; }
    public bool ToolOutputCurrent { get; init; }
    public bool ToolTemperature { get; init; }
    public bool ToolOutputMode { get; init; }
    public bool ToolDigitalOutput0Mode { get; init; }
    public bool ToolDigitalOutput1Mode { get; init; }

    // --- Indexed OUTPUT families ---
    public bool EnableInputBitRegisterX_Output { get; init; }
    public int[] InputBitRegisterX_Indices_Output { get; init; } = System.Array.Empty<int>(); // 64..127
    public bool EnableInputIntRegisterX_Output { get; init; }
    public int[] InputIntRegisterX_Indices_Output { get; init; } = System.Array.Empty<int>(); // 0..47
    public bool EnableInputDoubleRegisterX_Output { get; init; }
    public int[] InputDoubleRegisterX_Indices_Output { get; init; } = System.Array.Empty<int>(); // 0..47
    public bool EnableOutputBitRegisterX { get; init; }
    public int[] OutputBitRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 64..127
    public bool EnableOutputIntRegisterX { get; init; }
    public int[] OutputIntRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 0..47
    public bool EnableOutputDoubleRegisterX { get; init; }
    public int[] OutputDoubleRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 0..47

    // --- Inputs (PC -> Robot) ---
    public bool In_SpeedSliderMask { get; init; }
    public bool In_SpeedSliderFraction { get; init; }
    public bool In_StandardDigitalOutputMask { get; init; }
    public bool In_StandardDigitalOutput { get; init; }
    public bool In_ConfigurableDigitalOutputMask { get; init; }
    public bool In_ConfigurableDigitalOutput { get; init; }
    public bool In_StandardAnalogOutputMask { get; init; }
    public bool In_StandardAnalogOutputType { get; init; }
    public bool In_StandardAnalogOutput0 { get; init; }
    public bool In_StandardAnalogOutput1 { get; init; }
    public bool In_InputBitRegisters0To31 { get; init; }
    public bool In_InputBitRegisters32To63 { get; init; }
    public bool In_ExternalForceTorque { get; init; }

    // Indexed Inputs families
    public bool In_EnableInputBitRegisterX { get; init; }
    public int[] In_InputBitRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 64..127
    public bool In_EnableInputIntRegisterX { get; init; }
    public int[] In_InputIntRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 0..47
    public bool In_EnableInputDoubleRegisterX { get; init; }
    public int[] In_InputDoubleRegisterX_Indices { get; init; } = System.Array.Empty<int>(); // 0..47
}
