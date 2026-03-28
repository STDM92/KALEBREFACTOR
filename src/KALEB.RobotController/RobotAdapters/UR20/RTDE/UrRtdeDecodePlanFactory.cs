using System;
using System.Collections.Generic;
using System.Linq;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal static class UrRtdeDecodePlanFactory
{
    public static RtdeDecodePlan Build(UrRtdeRecipeSelection sel)
    {
        var list = new List<RtdeFieldSpec>(64);

        // Core in fixed order
        if (sel.ActualQ) list.Add(UrRtdeFieldCatalog.ActualQ);
        if (sel.ActualTcpPose) list.Add(UrRtdeFieldCatalog.ActualTcpPose);
        if (sel.RobotMode) list.Add(UrRtdeFieldCatalog.RobotMode);
        if (sel.SafetyMode) list.Add(UrRtdeFieldCatalog.SafetyMode);
        if (sel.SafetyStatus) list.Add(UrRtdeFieldCatalog.SafetyStatus);
        if (sel.RuntimeState) list.Add(UrRtdeFieldCatalog.RuntimeState);
        if (sel.RobotStatusBits) list.Add(UrRtdeFieldCatalog.RobotStatusBits);
        if (sel.SafetyStatusBits) list.Add(UrRtdeFieldCatalog.SafetyStatusBits);

        // Additional Outputs in stable catalog order
        void AddIf(bool flag, RtdeFieldSpec spec) { if (flag && !list.Contains(spec)) list.Add(spec); }

        AddIf(sel.Timestamp, UrRtdeFieldCatalog.Timestamp);
        AddIf(sel.TargetQ, UrRtdeFieldCatalog.TargetQ);
        AddIf(sel.TargetQd, UrRtdeFieldCatalog.TargetQd);
        AddIf(sel.TargetQdd, UrRtdeFieldCatalog.TargetQdd);
        AddIf(sel.TargetCurrent, UrRtdeFieldCatalog.TargetCurrent);
        AddIf(sel.TargetMoment, UrRtdeFieldCatalog.TargetMoment);
        AddIf(sel.ActualQd, UrRtdeFieldCatalog.ActualQd);
        AddIf(sel.ActualCurrent, UrRtdeFieldCatalog.ActualCurrent);
        AddIf(sel.ActualCurrentWindow, UrRtdeFieldCatalog.ActualCurrentWindow);
        AddIf(sel.ActualCurrentAsTorque, UrRtdeFieldCatalog.ActualCurrentAsTorque);
        AddIf(sel.JointControlOutput, UrRtdeFieldCatalog.JointControlOutput);
        AddIf(sel.ActualTcpSpeed, UrRtdeFieldCatalog.ActualTcpSpeed);
        AddIf(sel.ActualTcpForce, UrRtdeFieldCatalog.ActualTcpForce);
        AddIf(sel.TargetTcpPose, UrRtdeFieldCatalog.TargetTcpPose);
        AddIf(sel.TargetTcpSpeed, UrRtdeFieldCatalog.TargetTcpSpeed);
        AddIf(sel.TcpOffset, UrRtdeFieldCatalog.TcpOffset);
        AddIf(sel.ActualTcpAcceleration, UrRtdeFieldCatalog.ActualTcpAcceleration);
        AddIf(sel.TargetTcpAcceleration, UrRtdeFieldCatalog.TargetTcpAcceleration);
        AddIf(sel.ActualDigitalInputBits, UrRtdeFieldCatalog.ActualDigitalInputBits);
        AddIf(sel.ActualConfigurableDigitalInputBits, UrRtdeFieldCatalog.ActualConfigurableDigitalInputBits);
        AddIf(sel.JointTemperatures, UrRtdeFieldCatalog.JointTemperatures);
        AddIf(sel.ActualExecutionTime, UrRtdeFieldCatalog.ActualExecutionTime);
        AddIf(sel.TargetExecutionTime, UrRtdeFieldCatalog.TargetExecutionTime);
        AddIf(sel.JointMode, UrRtdeFieldCatalog.JointMode);
        AddIf(sel.ActualToolAccelerometer, UrRtdeFieldCatalog.ActualToolAccelerometer);
        AddIf(sel.SpeedScaling, UrRtdeFieldCatalog.SpeedScaling);
        AddIf(sel.TargetSpeedFraction, UrRtdeFieldCatalog.TargetSpeedFraction);
        AddIf(sel.ActualMomentum, UrRtdeFieldCatalog.ActualMomentum);
        AddIf(sel.ActualMainVoltage, UrRtdeFieldCatalog.ActualMainVoltage);
        AddIf(sel.ActualRobotVoltage, UrRtdeFieldCatalog.ActualRobotVoltage);
        AddIf(sel.ActualRobotCurrent, UrRtdeFieldCatalog.ActualRobotCurrent);
        AddIf(sel.ActualJointVoltage, UrRtdeFieldCatalog.ActualJointVoltage);
        AddIf(sel.ActualDigitalOutputBits, UrRtdeFieldCatalog.ActualDigitalOutputBits);
        AddIf(sel.ActualConfigurableDigitalOutputBits, UrRtdeFieldCatalog.ActualConfigurableDigitalOutputBits);
        AddIf(sel.ElbowPosition, UrRtdeFieldCatalog.ElbowPosition);
        AddIf(sel.ElbowVelocity, UrRtdeFieldCatalog.ElbowVelocity);
        AddIf(sel.AnalogIoTypes, UrRtdeFieldCatalog.AnalogIoTypes);
        AddIf(sel.StandardAnalogInput0, UrRtdeFieldCatalog.StandardAnalogInput0);
        AddIf(sel.StandardAnalogInput1, UrRtdeFieldCatalog.StandardAnalogInput1);
        AddIf(sel.StandardAnalogOutput0, UrRtdeFieldCatalog.StandardAnalogOutput0);
        AddIf(sel.StandardAnalogOutput1, UrRtdeFieldCatalog.StandardAnalogOutput1);
        AddIf(sel.IoCurrent, UrRtdeFieldCatalog.IoCurrent);
        AddIf(sel.InputBitRegisters0To31, UrRtdeFieldCatalog.InputBitRegisters0To31);
        AddIf(sel.InputBitRegisters32To63, UrRtdeFieldCatalog.InputBitRegisters32To63);
        AddIf(sel.OutputBitRegisters0To31, UrRtdeFieldCatalog.OutputBitRegisters0To31);
        AddIf(sel.OutputBitRegisters32To63, UrRtdeFieldCatalog.OutputBitRegisters32To63);
        AddIf(sel.ActualRobotEnergyConsumed, UrRtdeFieldCatalog.ActualRobotEnergyConsumed);
        AddIf(sel.ActualRobotBrakingEnergyDissipated, UrRtdeFieldCatalog.ActualRobotBrakingEnergyDissipated);
        AddIf(sel.Encoder0Raw, UrRtdeFieldCatalog.Encoder0Raw);
        AddIf(sel.Encoder1Raw, UrRtdeFieldCatalog.Encoder1Raw);
        AddIf(sel.Euromap67InputBits, UrRtdeFieldCatalog.Euromap67InputBits);
        AddIf(sel.Euromap67OutputBits, UrRtdeFieldCatalog.Euromap67OutputBits);
        AddIf(sel.Euromap67_24V_Voltage, UrRtdeFieldCatalog.Euromap67_24V_Voltage);
        AddIf(sel.Euromap67_24V_Current, UrRtdeFieldCatalog.Euromap67_24V_Current);
        AddIf(sel.ToolMode, UrRtdeFieldCatalog.ToolMode);
        AddIf(sel.ToolAnalogInputTypes, UrRtdeFieldCatalog.ToolAnalogInputTypes);
        AddIf(sel.ToolAnalogInput0, UrRtdeFieldCatalog.ToolAnalogInput0);
        AddIf(sel.ToolAnalogInput1, UrRtdeFieldCatalog.ToolAnalogInput1);
        AddIf(sel.ToolOutputVoltage, UrRtdeFieldCatalog.ToolOutputVoltage);
        AddIf(sel.ToolOutputCurrent, UrRtdeFieldCatalog.ToolOutputCurrent);
        AddIf(sel.ToolTemperature, UrRtdeFieldCatalog.ToolTemperature);
        AddIf(sel.ToolOutputMode, UrRtdeFieldCatalog.ToolOutputMode);
        AddIf(sel.ToolDigitalOutput0Mode, UrRtdeFieldCatalog.ToolDigitalOutput0Mode);
        AddIf(sel.ToolDigitalOutput1Mode, UrRtdeFieldCatalog.ToolDigitalOutput1Mode);
        AddIf(sel.TcpForceScalar, UrRtdeFieldCatalog.TcpForceScalar);
        AddIf(sel.JointPositionDeviationRatio, UrRtdeFieldCatalog.JointPositionDeviationRatio);
        AddIf(sel.CollisionDetectionRatio, UrRtdeFieldCatalog.CollisionDetectionRatio);
        AddIf(sel.FtRawWrench, UrRtdeFieldCatalog.FtRawWrench);
        AddIf(sel.WrenchCalcFromCurrents, UrRtdeFieldCatalog.WrenchCalcFromCurrents);
        AddIf(sel.Payload, UrRtdeFieldCatalog.Payload);
        AddIf(sel.PayloadCog, UrRtdeFieldCatalog.PayloadCog);
        AddIf(sel.PayloadInertia, UrRtdeFieldCatalog.PayloadInertia);
        AddIf(sel.ScriptControlLine, UrRtdeFieldCatalog.ScriptControlLine);
        AddIf(sel.TimeScaleSource, UrRtdeFieldCatalog.TimeScaleSource);
        AddIf(sel.TargetGravity, UrRtdeFieldCatalog.TargetGravity);
        AddIf(sel.TargetBaseAcceleration, UrRtdeFieldCatalog.TargetBaseAcceleration);

        // Indexed Outputs
        if (sel.EnableInputBitRegisterX_Output)
            foreach (var x in sel.InputBitRegisterX_Indices_Output) list.Add(UrRtdeFieldCatalog.InputBitRegisterX_Output(x));
        if (sel.EnableInputIntRegisterX_Output)
            foreach (var x in sel.InputIntRegisterX_Indices_Output) list.Add(UrRtdeFieldCatalog.InputIntRegisterX_Output(x));
        if (sel.EnableInputDoubleRegisterX_Output)
            foreach (var x in sel.InputDoubleRegisterX_Indices_Output) list.Add(UrRtdeFieldCatalog.InputDoubleRegisterX_Output(x));
        if (sel.EnableOutputBitRegisterX)
            foreach (var x in sel.OutputBitRegisterX_Indices) list.Add(UrRtdeFieldCatalog.OutputBitRegisterX(x));
        if (sel.EnableOutputIntRegisterX)
            foreach (var x in sel.OutputIntRegisterX_Indices) list.Add(UrRtdeFieldCatalog.OutputIntRegisterX(x));
        if (sel.EnableOutputDoubleRegisterX)
            foreach (var x in sel.OutputDoubleRegisterX_Indices) list.Add(UrRtdeFieldCatalog.OutputDoubleRegisterX(x));

        // De-duplicate while preserving order
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var final = new List<RtdeFieldSpec>(list.Count);
        foreach (var f in list)
        {
            if (seen.Add(f.Name)) final.Add(f);
        }

        return new RtdeDecodePlan(final);
    }
}
