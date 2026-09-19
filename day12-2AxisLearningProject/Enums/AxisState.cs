using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Enums
{
    //状态机中的“当前状态”
    public enum AxisState
    {
        Disabled,       //未使能
        Enabled,        //已使能，未回零
        Homing,         //正在回零
        Ready,          //已回零，可运动
        Moving,         //定位运动中
        Jogging,        //点动中
        Alarm           //报警
    }
}
