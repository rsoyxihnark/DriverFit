using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DriverFit
{
    /// <summary>
    /// Puts a hardware name such as PCI\VEN_8086&amp;DEV_9A03 into plain words.
    /// Only for reading: nothing here decides whether a driver fits.
    /// </summary>
    public static class DeviceNames
    {
        public sealed class Part
        {
            public string Text;
            public string Meaning;
        }

        // PCI and USB number their makers separately: 152D is Quanta on PCI and JMicron on USB.
        private static readonly Dictionary<string, string> PciMakers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "8086", "Intel" }, { "8087", "Intel" }, { "10DE", "NVIDIA" }, { "1002", "AMD" }, { "1022", "AMD" },
            { "10EC", "Realtek" }, { "152D", "Quanta" }, { "144D", "Samsung" }, { "1414", "Microsoft" },
            { "14E4", "Broadcom" }, { "168C", "Qualcomm Atheros" }, { "17CB", "Qualcomm" }, { "106B", "Apple" },
            { "14C3", "MediaTek" }, { "1B21", "ASMedia" }, { "1217", "O2Micro" }, { "1912", "Renesas" },
            { "197B", "JMicron" }, { "1106", "VIA" }, { "14F1", "Conexant" }, { "1013", "Cirrus Logic" },
            { "1344", "Micron" }, { "1C5C", "SK hynix" }, { "15B7", "SanDisk" }, { "1987", "Phison" },
            { "2646", "Kingston" }, { "1179", "Toshiba" }, { "17AA", "Lenovo" }, { "103C", "HP" },
            { "1028", "Dell" }, { "1043", "ASUS" }, { "1462", "MSI" }, { "1025", "Acer" }, { "1458", "Gigabyte" },
            { "1849", "ASRock" }, { "1558", "Clevo" }
        };

        private static readonly Dictionary<string, string> UsbMakers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "8086", "Intel" }, { "8087", "Intel" }, { "0955", "NVIDIA" }, { "0BDA", "Realtek" }, { "04E8", "Samsung" },
            { "046D", "Logitech" }, { "06CB", "Synaptics" }, { "138A", "Validity" }, { "1532", "Razer" },
            { "045E", "Microsoft" }, { "18D1", "Google" }, { "05AC", "Apple" }, { "0E8D", "MediaTek" },
            { "0781", "SanDisk" }, { "0951", "Kingston" }, { "04F2", "Chicony" }, { "13D3", "AzureWave" },
            { "5986", "Bison" }, { "27C6", "Goodix" }, { "04F3", "Elan" }, { "056A", "Wacom" }, { "17EF", "Lenovo" },
            { "03F0", "HP" }, { "413C", "Dell" }, { "0B05", "ASUS" }, { "152D", "JMicron" }, { "174C", "ASMedia" },
            { "1B1C", "Corsair" }, { "1038", "SteelSeries" }, { "054C", "Sony" }, { "043E", "LG" },
            { "2109", "VIA Labs" }, { "05E3", "Genesys Logic" }, { "0A5C", "Broadcom" }, { "0CF3", "Qualcomm Atheros" },
            { "0403", "FTDI" }, { "10C4", "Silicon Labs" }, { "067B", "Prolific" }
        };

        // parts of the mainboard and screens use letters instead
        private static readonly Dictionary<string, string> LetterMakers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "INT", "Intel" }, { "INTC", "Intel" }, { "MSFT", "Microsoft" }, { "NVDA", "NVIDIA" }, { "AMDI", "AMD" },
            { "QCOM", "Qualcomm" }, { "SYN", "Synaptics" }, { "SYNA", "Synaptics" }, { "ELAN", "Elan" }, { "WCOM", "Wacom" },
            { "GSM", "LG" }, { "LGD", "LG Display" }, { "SAM", "Samsung" }, { "SDC", "Samsung Display" }, { "DEL", "Dell" },
            { "AUO", "AU Optronics" }, { "BOE", "BOE" }, { "CMN", "Innolux" }, { "SHP", "Sharp" }, { "LEN", "Lenovo" },
            { "ACR", "Acer" }, { "BNQ", "BenQ" }, { "PHL", "Philips" }, { "AOC", "AOC" }
        };

        private static readonly Dictionary<string, string> Places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "PCI", "sits on the PCI bus" },
            { "USB", "is connected by USB" },
            { "ACPI", "is part of the mainboard and announced by the BIOS" },
            { "HID", "is an input device, like a mouse or a keyboard" },
            { "HDAUDIO", "is a sound chip behind an HD Audio controller" },
            { "INTELAUDIO", "is a sound device behind Intel's audio controller" },
            { "SWC", "is a software part that another driver added" },
            { "SWD", "was created by software" },
            { "ROOT", "was created by software" },
            { "UEFI", "is firmware that Windows can update" },
            { "BTHENUM", "is connected by Bluetooth" },
            { "BTH", "is connected by Bluetooth" },
            { "MONITOR", "is a screen" },
            { "DISPLAY", "is a screen" },
            { "USBSTOR", "is a USB drive" },
            { "SCSI", "is a drive" }
        };

        // what follows the backslash in names that a whole kind of device shares
        private static readonly string[] GeneralNames =
        {
            "PNP", "VEN_PNP", "Class_", "CC_", "ROOT_HUB", "COMPOSITE", "MS_COMP_", "Default_Monitor"
        };

        /// <summary>True for names shared by all devices of a kind, such as "any mouse".</summary>
        public static bool IsGeneral(string id)
        {
            int slash = id.IndexOf('\\');
            if (slash < 0)
                return true;
            string bus = id.Substring(0, slash);
            string rest = id.Substring(slash + 1);
            return GeneralNames.Any(name => rest.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                || (bus.Equals("PCI", StringComparison.OrdinalIgnoreCase)
                    && rest.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase) < 0);
        }

        private const string StandardPart = "a standard part, the same in every PC";

        public static List<Part> Explain(string id)
        {
            List<Part> parts = new List<Part>();
            int slash = id.IndexOf('\\');
            if (slash < 0)
            {
                Add(parts, id, "a general name that every device of this kind has");
                return parts;
            }

            string bus = id.Substring(0, slash);
            string place;
            Add(parts, bus, Places.TryGetValue(bus, out place) ? place : "how the device is connected");

            string[] fields = id.Substring(slash + 1).Split('&');
            bool soundChip = fields.Any(field => field.StartsWith("FUNC_", StringComparison.OrdinalIgnoreCase));
            foreach (string field in fields)
                Add(parts, field, Field(field, soundChip));
            return parts;
        }

        private static string Field(string field, bool soundChip)
        {
            if (field.StartsWith("UP:", StringComparison.OrdinalIgnoreCase))
                return "the kind of input device, as a number";
            int underscore = field.IndexOf('_');
            if (underscore <= 0)
                return ShortName(field);

            string key = field.Substring(0, underscore).ToUpperInvariant();
            string value = field.Substring(underscore + 1);
            switch (key)
            {
                case "VID":
                    return "made by " + Maker(UsbMakers, value);
                case "VEN":
                    return value.Equals("PNP", StringComparison.OrdinalIgnoreCase)
                        ? StandardPart : "made by " + Maker(LetterMakers.ContainsKey(value) ? LetterMakers : PciMakers, value);
                case "DEV":
                case "PID":
                    return "the model, number " + value;
                case "REV":
                    return "revision " + value;
                case "SUBSYS":
                    if (value.Length != 8)
                        return "the product it is built into";
                    // sound chips put the maker first, everything else puts it last
                    string maker = soundChip ? value.Substring(0, 4) : value.Substring(4);
                    string board = soundChip ? value.Substring(4) : value.Substring(0, 4);
                    return "built into board " + board + " by " + Maker(PciMakers, maker);
                case "MI":
                    int part;
                    return int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out part)
                        ? "part " + (part + 1) + " of a device with several parts"
                        : "one part of a device with several parts";
                case "CC":
                case "CLASS":
                case "SUBCLASS":
                case "PROT":
                    return "the kind of device, as a number";
                case "FUNC":
                    return value == "01" ? "the sound part of the chip" : "one part of the chip";
                case "CTLR":
                case "DSP":
                    return "the audio controller it belongs to";
                case "RES":
                    return "the number of this firmware";
                default:
                    return "a number chosen by the maker";
            }
        }

        /// <summary>Names like INTC1043: three or four letters for the maker, then four digits.</summary>
        private static string ShortName(string field)
        {
            if (field.StartsWith("PNP", StringComparison.OrdinalIgnoreCase))
                return StandardPart;
            string maker;
            int letters = field.Length - 4;
            if ((letters == 3 || letters == 4) && field.Skip(letters).All(Uri.IsHexDigit)
                && LetterMakers.TryGetValue(field.Substring(0, letters), out maker))
                return "made by " + maker + ", its number " + field.Substring(letters);
            if (field.StartsWith("Col", StringComparison.OrdinalIgnoreCase) && field.Length == 5)
                return "one part of a device with several parts";
            return "a name chosen by the maker";
        }

        private static string Maker(Dictionary<string, string> makers, string number)
        {
            string name;
            return makers.TryGetValue(number, out name) ? name : "maker number " + number;
        }

        private static void Add(List<Part> parts, string text, string meaning)
        {
            parts.Add(new Part { Text = text, Meaning = meaning });
        }
    }
}
