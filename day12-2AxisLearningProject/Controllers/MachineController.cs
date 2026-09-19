using day12_2AxisLearningProject.Enums;
using day12_2AxisLearningProject.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace day12_2AxisLearningProject.Controllers
{
    public class MachineController
    {
        private readonly AxisController _xAxisController;
        private readonly AxisModel _xAxis;

        public MachineState State { get; private set; } = MachineState.Idle;
        public MachineController(AxisController axisController, AxisModel axisModel)
        {
            _xAxisController = axisController;

            _xAxis = axisModel;
        }


    }
}
