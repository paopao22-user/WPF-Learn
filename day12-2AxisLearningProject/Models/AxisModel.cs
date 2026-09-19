using day12_2AxisLearningProject.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Models
{
    public class AxisModel
    {
        // ==========================
        // 当前状态
        // ==========================
        public AxisState State { get; set; } = AxisState.Disabled;

        // ==========================
        // 状态反馈
        // ==========================
        public bool ServoReady { get; set; }
        public bool Alarm { get; set; }
        public bool HomeDone { get; set; }  //轴的回原点已经完成

        public bool Busy { get; set; }

        public bool InPosition { get; set; }

        public bool PositiveLimit { get; set; }

        public bool NegativeLimit { get; set; }

        // ==========================
        // 位置
        // ==========================
        public double CurrentPosition { get; set; }

        public double TargetPosition { get; set; }

        public double MinPosition { get; set; } = 0;

        public double MaxPosition { get; set; } = 500;


        // ==========================
        // 运动参数
        // ==========================
        public double Velocity { get; set; } = 100;

        public double Acceleration { get; set; } = 200;
    }
}
