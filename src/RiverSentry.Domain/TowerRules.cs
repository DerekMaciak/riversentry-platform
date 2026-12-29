namespace RiverSentry.Domain;

/// <summary>The tower's health checks, in the bit order of the firmware's <c>rs_health_check_t</c>.</summary>
public static class TowerChecks
{
    public static readonly (string Name, string Label)[] All =
    [
        ("supplySense", "Supply voltage sensing"), ("dcInput", "External power"), ("battery", "Battery"),
        ("charging", "Charging"), ("waterSensor1", "Water sensor 1 test"), ("waterSensor2", "Water sensor 2 test"),
        ("amplifier", "Siren amplifier"), ("audioOutput", "Audio output"), ("sdCardPresent", "Sound card fitted"),
        ("sdCardResponds", "Sound card answers"), ("sdCardRead", "Sound card reads"), ("soundFiles", "Alarm recordings"),
        ("loraModule", "Tower radio (LoRa)"), ("wifiBleModule", "Wi-Fi and Bluetooth module"),
        ("wifiBleFirmware", "Wi-Fi and Bluetooth firmware"), ("identityChip", "Identity chip"),
        ("resetCause", "Last restart"), ("redLamp", "Red light"), ("whiteLamp", "White light"),
        ("converterOutput", "Light power converter"), ("speaker", "Speaker"), ("logicSupply", "Internal 3.3 V supply")
    ];
}
