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
    public class AxisController : IAxisController
    {
        public int AxisId { get; }

        public bool IsServoOn { get; private set; } = false;

        public bool IsAlarm { get; private set; } = false;

        public bool IsHomed { get; private set; } = false;

        public bool IsMoving { get; private set; } = false;

        public bool IsInPosition { get; private set; } = true;

        public double CurrentPosition { get; private set; } = 0.0;


        // 物理限位与到位公差 (单位: mm)
        private const double PosLimit = 1000.0;     // 正向软限位 1000mm
        private const double NegLimit = -10.0;       // 负向软限位 -10mm
        private const double InPosTolerance = 0.005; // 光栅尺到位允许误差 5微米

        private CancellationTokenSource _motionCts;

        //构造函数
        public AxisController(int axisId)
        {
            AxisId = axisId;
        }



        /// <summary>
        /// 动作 1：伺服使能与断电控制
        /// </summary>
        public void ServoEnable(bool enable)
        {
            if (IsAlarm && enable)
            {
                throw new InvalidOperationException($"[轴 {AxisId}] 驱动器存在报警未清除，禁止伺服使能！");
            }

            IsServoOn = enable;

            Console.WriteLine($"[轴 {AxisId}] 伺服使能状态切换为: {(IsServoOn ? "ON (已加电刚性锁定)" : "OFF (自由滑行)")}");
        }

        /// <summary>
        /// 动作 2：报警复位
        /// </summary>
        public void ResetAlarm()
        {
            IsAlarm = false;
            Console.WriteLine($"[轴 {AxisId}] 驱动器报警已复位。");
        }

        /// <summary>
        /// 动作 3：回原点 (建立绝对机械坐标系)
        /// </summary>
        public void GoHome()
        {
            if (!IsServoOn) throw new InvalidOperationException($"[轴 {AxisId}] 伺服未使能，禁止回零！");

            IsMoving = true;
            IsInPosition = false;

            Console.WriteLine($"[轴 {AxisId}] 正在负向搜索原点传感器与光栅尺 Z 相...");

            // 模拟异步回原点运动过程
            Task.Run(() =>
            {
                Thread.Sleep(1500); // 模拟回零搜索耗时
                CurrentPosition = 0.000;
                IsHomed = true;
                IsMoving = false;
                IsInPosition = true;
                Console.WriteLine($"[轴 {AxisId}] 回原点成功！机械坐标已重置为 0.000mm。");
            });
        }

        /// <summary>
        /// 动作 4：绝对定位运动
        /// </summary>
        public void MoveAbsolute(double targetPos, double speed, double acc)
        {
            // === 核心安全互锁检查 ===
            if (!IsServoOn)
                throw new InvalidOperationException($"[轴 {AxisId}] 错误：伺服未使能，无法执行运动！");
            if (!IsHomed)
                throw new InvalidOperationException($"[轴 {AxisId}] 严重危险：轴尚未回原点建立坐标，禁止绝对定位！");

            if (targetPos > PosLimit || targetPos < NegLimit)
                throw new ArgumentOutOfRangeException(nameof(targetPos), $"目标位置 {targetPos}mm 超出软限位范围 [{NegLimit}, {PosLimit}]");

            ExecuteMotionInternal(targetPos, speed);
        }

        /// <summary>
        /// 动作 5：相对定位运动
        /// </summary>
        public void MoveRelative(double distance, double speed, double acc)
        {
            double targetPos = CurrentPosition + distance;
            MoveAbsolute(targetPos, speed, acc);
        }


        /// <summary>
        /// 内部电机位移插补仿真循环
        /// </summary>
        private void ExecuteMotionInternal(double targetPos, double speed)
        {
            _motionCts?.Cancel();
            _motionCts = new CancellationTokenSource();
            var token = _motionCts.Token;

            IsMoving = true;
            IsInPosition = false;

            Task.Run(() =>
            {
                Console.WriteLine($"[轴 {AxisId}] 直线电机启动 -> 目标: {targetPos:F3}mm | 速度: {speed}mm/s");

                // 模拟闭环跟踪：按步进逼近目标
                while (!token.IsCancellationRequested)
                {
                    double delta = targetPos - CurrentPosition;

                    // 判断光栅尺到位公差
                    if (Math.Abs(delta) <= InPosTolerance)
                    {
                        CurrentPosition = targetPos;
                        break;
                    }

                    // 步进模拟位移
                    double step = Math.Sign(delta) * Math.Min(Math.Abs(delta), speed * 0.02);
                    CurrentPosition += step;

                    Thread.Sleep(20); // 20ms 控制周期
                }

                IsMoving = false;
                IsInPosition = true;
                Console.WriteLine($"[轴 {AxisId}] 到位成功！当前光栅尺读数: {CurrentPosition:F3}mm, InPosition 信号已置位。");
            }, token);
        }



        public void Stop(bool emergency = false)
        {
            _motionCts?.Cancel();
            IsMoving = false;
            Console.WriteLine($"[轴 {AxisId}] 发送{(emergency ? "【硬件急停】" : "【平滑减速停止】")}指令！");
        }
    }
}
