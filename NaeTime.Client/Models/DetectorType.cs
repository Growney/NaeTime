using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NaeTime.Client.Models;
public enum DetectorType
{
    ImmersionRC = 0b0000_0000_0000_0001,
    EthernetLapRF8Channel = 0b0000_0000_0000_0010 | ImmersionRC,

    NaeTime = 0b0000_0001_0000_0000,
    NaeTimeSerial = 0b0000_0010_0000_0000 | NaeTime,
    NaeTimeEthernet = 0b0000_0100_0000_0000 | NaeTime,

    FPVGate = 0b0001_0000_0000_0000,
    FPVGateNetwork = 0b0010_0000_0000_0000 | FPVGate,
}
