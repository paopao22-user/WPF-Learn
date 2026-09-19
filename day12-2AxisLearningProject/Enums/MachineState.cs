using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Enums
{
    /// <summary>
    /// 整台设备宏观生命周期状态枚举
    /// </summary>
    public enum MachineState
    {
        Idle,       // 待机态：系统上电，等待启动指令
        Init,       // 初始化：检查急停与报警，开启伺服使能
        Homing,     // 回零态：调度各轴执行寻零流程
        Ready,      // 就绪态：零点标定完毕，等待自动生产指令
        Running,    // 自动运行态：正在执行工艺动作流程
        Completed,  // 完成态：一个生产周期工步完成
        Alarm       // 报警态：任何环节异常触发停机
    }
}
