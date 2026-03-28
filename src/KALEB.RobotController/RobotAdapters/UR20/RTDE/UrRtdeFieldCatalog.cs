using System;
using System.Collections.Generic;
using static KALEB.RobotController.RobotAdapters.UR20.RtdeWire;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal static class UrRtdeFieldCatalog
{
    private static RtdeDecodeAction Skip(int n) => (byte[] _, ref int ofs, UrStateSnapshot __) => ofs += n;

    private static RtdeFieldSpec Make(string name, RtdeType type, RtdeDecodeAction? decode = null)
        => new RtdeFieldSpec(name, type, RtdeTypeUtil.ByteLenOf(type), decode ?? Skip(RtdeTypeUtil.ByteLenOf(type)));

    // --- Core defaults (decode into snapshot) ---
    internal static RtdeFieldSpec ActualQ => new RtdeFieldSpec(
        "actual_q", RtdeType.VECTOR6D, RtdeTypeUtil.ByteLenOf(RtdeType.VECTOR6D),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.J0 = ReadDoubleBE(buf, ofs + 0);
            snap.J1 = ReadDoubleBE(buf, ofs + 8);
            snap.J2 = ReadDoubleBE(buf, ofs + 16);
            snap.J3 = ReadDoubleBE(buf, ofs + 24);
            snap.J4 = ReadDoubleBE(buf, ofs + 32);
            snap.J5 = ReadDoubleBE(buf, ofs + 40);
            ofs += 48;
        });

    internal static RtdeFieldSpec ActualTcpPose => new RtdeFieldSpec(
        "actual_TCP_pose", RtdeType.VECTOR6D, RtdeTypeUtil.ByteLenOf(RtdeType.VECTOR6D),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.TcpX = ReadDoubleBE(buf, ofs + 0);
            snap.TcpY = ReadDoubleBE(buf, ofs + 8);
            snap.TcpZ = ReadDoubleBE(buf, ofs + 16);
            snap.TcpRx = ReadDoubleBE(buf, ofs + 24);
            snap.TcpRy = ReadDoubleBE(buf, ofs + 32);
            snap.TcpRz = ReadDoubleBE(buf, ofs + 40);
            ofs += 48;
        });

    internal static RtdeFieldSpec RobotMode => new RtdeFieldSpec(
        "robot_mode", RtdeType.INT32, RtdeTypeUtil.ByteLenOf(RtdeType.INT32),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            var raw = ReadInt32BE(buf, ofs); ofs += 4;
            snap.RobotModeRaw = raw;
            snap.RobotMode = Enum.IsDefined(typeof(UrRobotMode), raw) ? (UrRobotMode)raw : UrRobotMode.DISCONNECTED;
        });

    internal static RtdeFieldSpec SafetyMode => new RtdeFieldSpec(
        "safety_mode", RtdeType.INT32, RtdeTypeUtil.ByteLenOf(RtdeType.INT32),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            var raw = ReadInt32BE(buf, ofs); ofs += 4;
            snap.SafetyModeRaw = raw;
            snap.SafetyMode = UrSafetyMode.Unknown;
        });

    internal static RtdeFieldSpec RuntimeState => new RtdeFieldSpec(
        "runtime_state", RtdeType.UINT32, RtdeTypeUtil.ByteLenOf(RtdeType.UINT32),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.RuntimeStateRaw = unchecked((int)ReadUInt32BE(buf, ofs)); ofs += 4;
        });

    internal static RtdeFieldSpec RobotStatusBits => new RtdeFieldSpec(
        "robot_status_bits", RtdeType.UINT32, RtdeTypeUtil.ByteLenOf(RtdeType.UINT32),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.RobotStatusBits = ReadUInt32BE(buf, ofs); ofs += 4;
            // Derivatives (keep light and compatible with existing UI expectations)
            snap.PowerOn = (snap.RobotStatusBits & 0x1) != 0;
            snap.ProgramRunning = (snap.RobotStatusBits & 0x2) != 0;
        });

    internal static RtdeFieldSpec SafetyStatusBits => new RtdeFieldSpec(
        "safety_status_bits", RtdeType.UINT32, RtdeTypeUtil.ByteLenOf(RtdeType.UINT32),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.SafetyStatusBits = ReadUInt32BE(buf, ofs); ofs += 4;
            snap.EmergencyStop = (snap.SafetyStatusBits & ((1u << 6) | (1u << 7))) != 0;
            snap.ProtectiveStop = (snap.SafetyStatusBits & (1u << 2) | (1u << 5)) != 0;
        });

    // safety_status (INT32) exists in Outputs; default skip
    internal static RtdeFieldSpec SafetyStatus => new(
        "safety_status",
        RtdeType.INT32,
        RtdeTypeUtil.ByteLenOf(RtdeType.INT32),
        static (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            int raw = ReadInt32BE(buf, ofs);
            ofs += 4;



            snap.SafetyStatusRaw = raw;

            snap.SafetyStatus = raw switch
            {
                1  => UrSafetyStatus.NORMAL,
                2  => UrSafetyStatus.REDUCED,
                3  => UrSafetyStatus.PROTECTIVE_STOP,
                4  => UrSafetyStatus.RECOVERY,
                5  => UrSafetyStatus.SAFEGUARD_STOP,
                6  => UrSafetyStatus.SYSTEM_EMERGENCY_STOP,
                7  => UrSafetyStatus.ROBOT_EMERGENCY_STOP,
                8  => UrSafetyStatus.VIOLATION,
                9  => UrSafetyStatus.FAULT,
                12 => UrSafetyStatus.AUTOMATIC_MODE_SAFEGUARD_STOP,
                13 => UrSafetyStatus.SYSTEM_THREE_POSITION_ENABLING_STOP,
                14 => UrSafetyStatus.TP_THREE_POSITION_ENABLING_STOP,
                15 => UrSafetyStatus.IMMI_EMERGENCY_STOP,
                16 => UrSafetyStatus.IMMI_SAFEGUARD_STOP,
                17 => UrSafetyStatus.PROFISAFE_WAITING_FOR_PARAMETERS,
                18 => UrSafetyStatus.PROFISAFE_AUTOMATIC_MODE_SAFEGUARD_STOP,
                19 => UrSafetyStatus.PROFISAFE_SAFEGUARD_STOP,
                20 => UrSafetyStatus.PROFISAFE_EMERGENCY_STOP,
                22 => UrSafetyStatus.SAFETY_API_SAFEGUARD_STOP,
                _  => UrSafetyStatus.Unknown
            };
        });


    // --- General helpers to create SKIP specs ---
    private static RtdeFieldSpec Skip(string name, RtdeType type) => Make(name, type);

    // --- All remaining OUTPUT specs (skip by default) ---
    internal static RtdeFieldSpec Timestamp => Skip("timestamp", RtdeType.DOUBLE);
    internal static RtdeFieldSpec TargetQ => Skip("target_q", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetQd => Skip("target_qd", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetQdd => Skip("target_qdd", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetCurrent => Skip("target_current", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetMoment => Skip("target_moment", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualQd => Skip("actual_qd", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualCurrent => Skip("actual_current", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualCurrentWindow => Skip("actual_current_window", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualCurrentAsTorque => Skip("actual_current_as_torque", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec JointControlOutput => Skip("joint_control_output", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualTcpSpeed => Skip("actual_TCP_speed", RtdeType.VECTOR6D);


    internal static RtdeFieldSpec ActualTcpForce => new RtdeFieldSpec(
        "actual_TCP_force", RtdeType.VECTOR6D, RtdeTypeUtil.ByteLenOf(RtdeType.VECTOR6D),
        (byte[] buf, ref int ofs, UrStateSnapshot snap) =>
        {
            snap.TcpFX = ReadDoubleBE(buf, ofs + 0);
            snap.TcpFY = ReadDoubleBE(buf, ofs + 8);
            snap.TcpFZ = ReadDoubleBE(buf, ofs + 16);
            snap.TcpFRx = ReadDoubleBE(buf, ofs + 24);
            snap.TcpFRy = ReadDoubleBE(buf, ofs + 32);
            snap.TcpFRz = ReadDoubleBE(buf, ofs + 40);
            ofs += 48;
        });
    internal static RtdeFieldSpec TargetTcpPose => Skip("target_TCP_pose", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetTcpSpeed => Skip("target_TCP_speed", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TcpOffset => Skip("tcp_offset", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualTcpAcceleration => Skip("actual_TCP_acceleration", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec TargetTcpAcceleration => Skip("target_TCP_acceleration", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualDigitalInputBits => Skip("actual_digital_input_bits", RtdeType.UINT64);
    internal static RtdeFieldSpec ActualConfigurableDigitalInputBits => Skip("actual_configurable_digital_input_bits", RtdeType.UINT64);
    internal static RtdeFieldSpec JointTemperatures => Skip("joint_temperatures", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualExecutionTime => Skip("actual_execution_time", RtdeType.DOUBLE);
    internal static RtdeFieldSpec TargetExecutionTime => Skip("target_execution_time", RtdeType.DOUBLE);
    internal static RtdeFieldSpec JointMode => Skip("joint_mode", RtdeType.VECTOR6INT32);
    internal static RtdeFieldSpec ActualToolAccelerometer => Skip("actual_tool_accelerometer", RtdeType.VECTOR3D);
    internal static RtdeFieldSpec SpeedScaling => Skip("speed_scaling", RtdeType.DOUBLE);
    internal static RtdeFieldSpec TargetSpeedFraction => Skip("target_speed_fraction", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualMomentum => Skip("actual_momentum", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualMainVoltage => Skip("actual_main_voltage", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualRobotVoltage => Skip("actual_robot_voltage", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualRobotCurrent => Skip("actual_robot_current", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualJointVoltage => Skip("actual_joint_voltage", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ActualDigitalOutputBits => Skip("actual_digital_output_bits", RtdeType.UINT64);
    internal static RtdeFieldSpec ActualConfigurableDigitalOutputBits => Skip("actual_configurable_digital_output_bits", RtdeType.UINT64);
    internal static RtdeFieldSpec ElbowPosition => Skip("elbow_position", RtdeType.VECTOR3D);
    internal static RtdeFieldSpec ElbowVelocity => Skip("elbow_velocity", RtdeType.VECTOR3D);
    internal static RtdeFieldSpec AnalogIoTypes => Skip("analog_io_types", RtdeType.UINT32);
    internal static RtdeFieldSpec StandardAnalogInput0 => Skip("standard_analog_input0", RtdeType.DOUBLE);
    internal static RtdeFieldSpec StandardAnalogInput1 => Skip("standard_analog_input1", RtdeType.DOUBLE);
    internal static RtdeFieldSpec StandardAnalogOutput0 => Skip("standard_analog_output0", RtdeType.DOUBLE);
    internal static RtdeFieldSpec StandardAnalogOutput1 => Skip("standard_analog_output1", RtdeType.DOUBLE);
    internal static RtdeFieldSpec IoCurrent => Skip("io_current", RtdeType.DOUBLE);
    internal static RtdeFieldSpec InputBitRegisters0To31 => Skip("input_bit_registers0_to_31", RtdeType.UINT32);
    internal static RtdeFieldSpec InputBitRegisters32To63 => Skip("input_bit_registers32_to_63", RtdeType.UINT32);
    internal static RtdeFieldSpec OutputBitRegisters0To31 => Skip("output_bit_registers0_to_31", RtdeType.UINT32);
    internal static RtdeFieldSpec OutputBitRegisters32To63 => Skip("output_bit_registers32_to_63", RtdeType.UINT32);
    internal static RtdeFieldSpec ActualRobotEnergyConsumed => Skip("actual_robot_energy_consumed", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ActualRobotBrakingEnergyDissipated => Skip("actual_robot_braking_energy_dissipated", RtdeType.DOUBLE);
    internal static RtdeFieldSpec Encoder0Raw => Skip("encoder0_raw", RtdeType.INT32);
    internal static RtdeFieldSpec Encoder1Raw => Skip("encoder1_raw", RtdeType.INT32);
    internal static RtdeFieldSpec Euromap67InputBits => Skip("euromap67_input_bits", RtdeType.UINT32);
    internal static RtdeFieldSpec Euromap67OutputBits => Skip("euromap67_output_bits", RtdeType.UINT32);
    internal static RtdeFieldSpec Euromap67_24V_Voltage => Skip("euromap67_24V_voltage", RtdeType.DOUBLE);
    internal static RtdeFieldSpec Euromap67_24V_Current => Skip("euromap67_24V_current", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ToolMode => Skip("tool_mode", RtdeType.UINT32);
    internal static RtdeFieldSpec ToolAnalogInputTypes => Skip("tool_analog_input_types", RtdeType.UINT32);
    internal static RtdeFieldSpec ToolAnalogInput0 => Skip("tool_analog_input0", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ToolAnalogInput1 => Skip("tool_analog_input1", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ToolOutputVoltage => Skip("tool_output_voltage", RtdeType.INT32);
    internal static RtdeFieldSpec ToolOutputCurrent => Skip("tool_output_current", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ToolTemperature => Skip("tool_temperature", RtdeType.DOUBLE);
    internal static RtdeFieldSpec ToolOutputMode => Skip("tool_output_mode", RtdeType.UINT8);
    internal static RtdeFieldSpec ToolDigitalOutput0Mode => Skip("tool_digital_output0_mode", RtdeType.UINT8);
    internal static RtdeFieldSpec ToolDigitalOutput1Mode => Skip("tool_digital_output1_mode", RtdeType.UINT8);
    internal static RtdeFieldSpec TcpForceScalar => Skip("tcp_force_scalar", RtdeType.DOUBLE);
    internal static RtdeFieldSpec JointPositionDeviationRatio => Skip("joint_position_deviation_ratio", RtdeType.DOUBLE);
    internal static RtdeFieldSpec CollisionDetectionRatio => Skip("collision_detection_ratio", RtdeType.DOUBLE);
    internal static RtdeFieldSpec FtRawWrench => Skip("ft_raw_wrench", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec WrenchCalcFromCurrents => Skip("wrench_calc_from_currents", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec Payload => Skip("payload", RtdeType.DOUBLE);
    internal static RtdeFieldSpec PayloadCog => Skip("payload_cog", RtdeType.VECTOR3D);
    internal static RtdeFieldSpec PayloadInertia => Skip("payload_inertia", RtdeType.VECTOR6D);
    internal static RtdeFieldSpec ScriptControlLine => Skip("script_control_line", RtdeType.UINT32);
    internal static RtdeFieldSpec TimeScaleSource => Skip("time_scale_source", RtdeType.INT32);
    internal static RtdeFieldSpec TargetGravity => Skip("target_gravity", RtdeType.VECTOR3D);
    internal static RtdeFieldSpec TargetBaseAcceleration => Skip("target_base_acceleration", RtdeType.VECTOR6D);

    // Indexed OUTPUT families (X in ranges)
    internal static RtdeFieldSpec InputBitRegisterX_Output(int x)
        => Make($"input_bit_register_{x}", RtdeType.BOOL);
    internal static RtdeFieldSpec InputIntRegisterX_Output(int x)
        => Make($"input_int_register_{x}", RtdeType.INT32);
    internal static RtdeFieldSpec InputDoubleRegisterX_Output(int x)
        => Make($"input_double_register_{x}", RtdeType.DOUBLE);
    internal static RtdeFieldSpec OutputBitRegisterX(int x)
        => Make($"output_bit_register_{x}", RtdeType.BOOL);
    internal static RtdeFieldSpec OutputIntRegisterX(int x)
        => Make($"output_int_register_{x}", RtdeType.INT32);
    internal static RtdeFieldSpec OutputDoubleRegisterX(int x)
        => Make($"output_double_register_{x}", RtdeType.DOUBLE);

    // --- INPUT specs (PC -> Robot) ---
    internal static RtdeFieldSpec In_SpeedSliderMask => Skip("speed_slider_mask", RtdeType.UINT32);
    internal static RtdeFieldSpec In_SpeedSliderFraction => Skip("speed_slider_fraction", RtdeType.DOUBLE);
    internal static RtdeFieldSpec In_StandardDigitalOutputMask => Skip("standard_digital_output_mask", RtdeType.UINT8);
    internal static RtdeFieldSpec In_StandardDigitalOutput => Skip("standard_digital_output", RtdeType.UINT8);
    internal static RtdeFieldSpec In_ConfigurableDigitalOutputMask => Skip("configurable_digital_output_mask", RtdeType.UINT8);
    internal static RtdeFieldSpec In_ConfigurableDigitalOutput => Skip("configurable_digital_output", RtdeType.UINT8);
    internal static RtdeFieldSpec In_StandardAnalogOutputMask => Skip("standard_analog_output_mask", RtdeType.UINT8);
    internal static RtdeFieldSpec In_StandardAnalogOutputType => Skip("standard_analog_output_type", RtdeType.UINT8);
    internal static RtdeFieldSpec In_StandardAnalogOutput0 => Skip("standard_analog_output_0", RtdeType.DOUBLE);
    internal static RtdeFieldSpec In_StandardAnalogOutput1 => Skip("standard_analog_output_1", RtdeType.DOUBLE);
    internal static RtdeFieldSpec In_InputBitRegisters0To31 => Skip("input_bit_registers0_to_31", RtdeType.UINT32);
    internal static RtdeFieldSpec In_InputBitRegisters32To63 => Skip("input_bit_registers32_to_63", RtdeType.UINT32);
    internal static RtdeFieldSpec In_ExternalForceTorque => Skip("external_force_torque", RtdeType.VECTOR6D);

    // Indexed INPUT families
    internal static RtdeFieldSpec In_InputBitRegisterX(int x) => Make($"input_bit_register_{x}", RtdeType.BOOL);
    internal static RtdeFieldSpec In_InputIntRegisterX(int x) => Make($"input_int_register_{x}", RtdeType.INT32);
    internal static RtdeFieldSpec In_InputDoubleRegisterX(int x) => Make($"input_double_register_{x}", RtdeType.DOUBLE);

    // Utility enumerations of all outputs/inputs in a stable canonical order (excluding indexed families)
    internal static readonly IReadOnlyList<RtdeFieldSpec> AllOutputs = new List<RtdeFieldSpec>
    {
        Timestamp, TargetQ, TargetQd, TargetQdd, TargetCurrent, TargetMoment,
        ActualQ, ActualQd, ActualCurrent, ActualCurrentWindow, ActualCurrentAsTorque, JointControlOutput,
        ActualTcpPose, ActualTcpSpeed, ActualTcpForce, TargetTcpPose, TargetTcpSpeed, TcpOffset,
        ActualTcpAcceleration, TargetTcpAcceleration,
        ActualDigitalInputBits, ActualConfigurableDigitalInputBits,
        JointTemperatures,
        ActualExecutionTime, TargetExecutionTime,
        RobotMode, JointMode, SafetyMode, SafetyStatus, ActualToolAccelerometer,
        SpeedScaling, TargetSpeedFraction, ActualMomentum,
        ActualMainVoltage, ActualRobotVoltage, ActualRobotCurrent, ActualJointVoltage,
        ActualDigitalOutputBits, ActualConfigurableDigitalOutputBits,
        RuntimeState,
        ElbowPosition, ElbowVelocity,
        RobotStatusBits, SafetyStatusBits,
        AnalogIoTypes, StandardAnalogInput0, StandardAnalogInput1, StandardAnalogOutput0, StandardAnalogOutput1,
        IoCurrent,
        InputBitRegisters0To31, InputBitRegisters32To63,
        OutputBitRegisters0To31, OutputBitRegisters32To63,
        ActualRobotEnergyConsumed, ActualRobotBrakingEnergyDissipated,
        Encoder0Raw, Encoder1Raw,
        Euromap67InputBits, Euromap67OutputBits, Euromap67_24V_Voltage, Euromap67_24V_Current,
        ToolMode, ToolAnalogInputTypes, ToolAnalogInput0, ToolAnalogInput1, ToolOutputVoltage, ToolOutputCurrent, ToolTemperature,
        ToolOutputMode, ToolDigitalOutput0Mode, ToolDigitalOutput1Mode,
        TcpForceScalar, JointPositionDeviationRatio, CollisionDetectionRatio,
        FtRawWrench, WrenchCalcFromCurrents,
        Payload, PayloadCog, PayloadInertia,
        ScriptControlLine, TimeScaleSource,
        TargetGravity, TargetBaseAcceleration
    };

    internal static readonly IReadOnlyList<RtdeFieldSpec> AllInputs = new List<RtdeFieldSpec>
    {
        In_SpeedSliderMask, In_SpeedSliderFraction,
        In_StandardDigitalOutputMask, In_StandardDigitalOutput,
        In_ConfigurableDigitalOutputMask, In_ConfigurableDigitalOutput,
        In_StandardAnalogOutputMask, In_StandardAnalogOutputType,
        In_StandardAnalogOutput0, In_StandardAnalogOutput1,
        In_InputBitRegisters0To31, In_InputBitRegisters32To63,
        In_ExternalForceTorque
    };
}
