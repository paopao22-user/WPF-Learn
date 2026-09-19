using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_1轴运动
{
    /// <summary>
    /// 单轴伺服运动控制统一标准接口
    /// </summary>
    public interface IAxisController
    {
        // 轴的核心状态属性
        int AxisId { get; }
        bool IsServoOn { get; }         // 伺服使能状态
        bool IsAlarm { get; }           // 驱动器报警信号
        bool IsHomed { get; }           // 是否已完成回原点
        bool IsMoving { get; }          // 是否正在运动中
        bool IsInPosition { get; }      // 是否运动精准到位
        double CurrentPosition { get; } // 当前物理坐标 (mm)


        // 核心动作指令
        void ServoEnable(bool enable);
        void ResetAlarm();
        void GoHome();
        void MoveAbsolute(double targetPos, double speed, double acc);
        void MoveRelative(double distance, double speed, double acc);
        void Stop(bool emergency = false);

    }
}
