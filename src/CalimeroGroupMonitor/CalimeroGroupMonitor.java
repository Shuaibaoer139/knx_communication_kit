import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.time.Instant;
import java.util.Set;
import tuwien.auto.calimero.FrameEvent;
import tuwien.auto.calimero.GroupAddress;
import tuwien.auto.calimero.IndividualAddress;
import tuwien.auto.calimero.KNXListener;
import tuwien.auto.calimero.KNXException;
import tuwien.auto.calimero.cemi.CEMILData;
import tuwien.auto.calimero.datapoint.StateDP;
import tuwien.auto.calimero.dptxlator.DPTXlator1BitControlled;
import tuwien.auto.calimero.dptxlator.DPTXlator2ByteFloat;
import tuwien.auto.calimero.dptxlator.DPTXlator2ByteUnsigned;
import tuwien.auto.calimero.dptxlator.DPTXlator3BitControlled;
import tuwien.auto.calimero.dptxlator.DPTXlator8BitEnum;
import tuwien.auto.calimero.dptxlator.DPTXlator8BitUnsigned;
import tuwien.auto.calimero.dptxlator.DPTXlatorSceneControl;
import tuwien.auto.calimero.dptxlator.DPTXlatorSceneNumber;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.NetworkLinkListener;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.Destination;
import tuwien.auto.calimero.mgmt.ManagementClient;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;
import tuwien.auto.calimero.mgmt.PropertyAccess;
import tuwien.auto.calimero.process.ProcessCommunicatorImpl;
import tuwien.auto.calimero.serial.usb.Device;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/**
 * Line-oriented KNX group monitor used by the Windows desktop front end.
 * Output protocol:
 *   READY|USB|TOOL
 *   GROUP|epochMillis|service|priority|source|destination|hop|payloadHex
 *   INFO|requestId|individualAddress|DD0|manufacturer|progMode
 *   PROGMODE|individualAddress|before|after|action
 *   ERROR|message
 */
public final class CalimeroGroupMonitor {
    private CalimeroGroupMonitor() {}

    public static void main(String[] args) throws Exception {
        String usbDevice = args.length > 0 ? args[0] : "auto";
        String toolAddress = args.length > 1 ? args[1] : "1.0.65";
        IndividualAddress tool = new IndividualAddress(toolAddress);
        Device selected=KitUsb.discover(usbDevice);
        String actualUsbDevice=KitUsb.id(selected);
        KNXNetworkLinkUsb link=KitUsb.open(selected,tool,usbDevice);
        ManagementClientImpl management = new ManagementClientImpl(link);
        management.responseTimeout(java.time.Duration.ofSeconds(3));
        ProcessCommunicatorImpl process = new ProcessCommunicatorImpl(link);
        process.responseTimeout(java.time.Duration.ofSeconds(5));
        link.addLinkListener(new NetworkLinkListener() {
            @Override
            public void indication(FrameEvent event) {
                if (!(event.getFrame() instanceof CEMILData)) {
                    return;
                }
                CEMILData frame = (CEMILData) event.getFrame();
                if (!(frame.getDestination() instanceof GroupAddress)) {
                    return;
                }
                String service = serviceName(frame.getPayload());
                System.out.println(
                        "GROUP|" + Instant.now().toEpochMilli()
                                + "|" + service
                                + "|" + frame.getPriority()
                                + "|" + frame.getSource()
                                + "|" + frame.getDestination()
                                + "|" + frame.getHopCount()
                                + "|" + hex(frame.getPayload()));
                System.out.flush();
            }
        });

        Runtime.getRuntime().addShutdownHook(new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    link.close();
                }
                catch (Exception ignored) {
                    // Process is already stopping.
                }
            }
        }));
        System.out.println("READY|" + actualUsbDevice + "|" + toolAddress);
        System.out.flush();
        BufferedReader input = new BufferedReader(
                new InputStreamReader(System.in));
        String command;
        while ((command = input.readLine()) != null) {
            if ("QUIT".equalsIgnoreCase(command.trim())) {
                break;
            }
            try {
                handleCommand(process, management, tool, command);
            }
            catch (Exception error) {
                System.out.println("ERROR|" + escape(error.toString()));
                System.out.flush();
            }
        }
        link.close();
    }

    private static void handleCommand(
            ProcessCommunicatorImpl process,
            ManagementClientImpl management,
            IndividualAddress tool,
            String command) throws Exception {
        String[] parts = command.split("\\|", -1);
        if ("INFO".equals(parts[0])) {
            boolean sample = parts.length == 4 && "SAMPLE".equals(parts[3]);
            boolean detailed = sample || (parts.length == 4 && "DETAIL".equals(parts[3]));
            if ((!detailed && parts.length != 3) || !parts[1].matches("[0-9a-f]{32}"))
                throw new IllegalArgumentException("usage: INFO|requestId|address[|DETAIL|SAMPLE]");
            try {
                String info = deviceInfo(management, tool, parts[2], detailed, sample);
                System.out.println("INFO|" + parts[1] + "|" + info);
            } catch (Exception error) {
                System.out.println("INFO-ERROR|" + parts[1] + "|" + escape(error.toString()));
            }
            System.out.flush();
            return;
        }
        if ("PROGMODE".equals(parts[0])) {
            handleProgrammingMode(management, parts);
            return;
        }
        if ("RESTART".equals(parts[0]) || "ARESTART".equals(parts[0])) {
            handleRestart(management, parts);
            return;
        }
        if (parts.length < 3) {
            throw new IllegalArgumentException("invalid command");
        }
        GroupAddress address = new GroupAddress(parts[1]);
        String dpt = parts[2];
        if ("WRITE".equals(parts[0])) {
            if (parts.length < 4) {
                throw new IllegalArgumentException("write value missing");
            }
            byte[] data = encodeValue(dpt, parts[3]);
            write(process, address, data, dpt);
            System.out.println("TX|" + address + "|" + dpt + "|" + parts[3]);
            System.out.flush();
            return;
        }
        if ("READ".equals(parts[0])) {
            String result = read(process, address, dpt);
            System.out.println("READ-RESULT|" + address + "|" + dpt + "|" + escape(result));
            System.out.flush();
            return;
        }
        throw new IllegalArgumentException("unknown command " + parts[0]);
    }

    static String deviceInfo(ManagementClient management, IndividualAddress tool, String address, boolean detailed)
            throws Exception {
        return deviceInfo(management, tool, address, detailed, false);
    }

    static String deviceInfo(ManagementClient management, IndividualAddress tool, String address,
                             boolean detailed, boolean sample)
            throws Exception {
        IndividualAddress target = new IndividualAddress(address);
        if (!target.toString().equals(address) || target.equals(tool))
            throw new IllegalArgumentException("select a remote address in area.line.device format");
        byte[] dd0;
        try (Destination d = management.createDestination(target, false)) {
            dd0 = management.readDeviceDesc(d, 0);
        }
        if (dd0 == null || dd0.length != 2) throw new IllegalStateException("invalid DD0 response");
        String manufacturer = optionalInfo(management, target, PropertyAccess.PID.MANUFACTURER_ID);
        String mode = optionalInfo(management, target, PropertyAccess.PID.PROGMODE);
        String mask = hex(dd0).replace(" ", "");
        String info = target + "|" + mask + "|" + manufacturer + "|" + mode;
        if (!detailed) return info;
        return info + details(management, target, mask, sample, manufacturer);
    }

    private static String optionalInfo(ManagementClient management, IndividualAddress target, int pid)
            throws InterruptedException {
        // A device may answer DD0 but not expose both device-object properties.
        try (Destination d = management.createDestination(target, true)) {
            byte[] value = management.readProperty(d, 0, pid, 1, 1);
            if (value == null) return "?";
            if (pid == PropertyAccess.PID.PROGMODE)
                return value.length == 1 ? Integer.toString(value[0] & 1) : "?";
            return value.length == 2 ? hex(value).replace(" ", "") : "?";
        } catch (KNXException unavailable) {
            return "?";
        }
    }

    // Object 0 mirrors Factory Kit's KNX bus info. Application identity must
    // come from an actual type-3 interface object, never from device PID 13.
    static String details(ManagementClient management, IndividualAddress target, String mask)
            throws InterruptedException {
        return details(management, target, mask, false, "");
    }

    private static String details(ManagementClient management, IndividualAddress target, String mask,
                                  boolean sample, String manufacturer)
            throws InterruptedException {
        DetailReader reader = new DetailReader(management, target);
        String[] refs = new String[5];
        String program = "";
        String[] expectedKeys = {"", "address", "association", "groupObject", "application"};
        reader.add("serial", 0, PropertyAccess.PID.SERIAL_NUMBER, 6);
        reader.add("order", 0, PropertyAccess.PID.ORDER_INFO, 10);
        reader.add("hardware", 0, 78, 6);
        reader.add("apdu", 0, PropertyAccess.PID.MAX_APDULENGTH, 2);
        boolean systemB07 = "07B0".equals(mask);
        if (!systemB07) reader.add("deviceVersion", 0, PropertyAccess.PID.PROGRAM_VERSION, 5);
        // Pilot products expose the table and application objects at 1..4.
        // Check their types instead of assuming any particular ordering.
        for (int i : new int[] {4, 1, 2, 3}) {
            String type = reader.read(i, PropertyAccess.PID.OBJECT_TYPE, 2);
            String key = switch (type) {
                case "0001" -> "address";
                case "0002" -> "association";
                case "0009" -> "groupObject";
                case "0003" -> "application";
                default -> null;
            };
            if (key == null) continue;
            reader.out.append("|").append(key).append(i).append("=");
            String loaded = reader.read(i, PropertyAccess.PID.LOAD_STATE_CONTROL, 1);
            reader.out.append(loaded);
            String ref = null;
            if ("application".equals(key)) {
                String version = reader.read(i, PropertyAccess.PID.PROGRAM_VERSION, 5);
                if (i == 4) program = version;
                reader.out.append(",").append(version);
                reader.out.append(",").append(reader.read(i, PropertyAccess.PID.RUN_STATE_CONTROL, 1));
                // MV-07B0 ApplicationDataPtr: object 4, PID 7, Ptr_StandardMemory.
                // Keep the separate PID 51 parameter reference for other profiles.
                if (systemB07 && i == 4) {
                    reader.out.append(",?");
                    ref = reader.read(i, PropertyAccess.PID.TABLE_REFERENCE, 4);
                    reader.out.append("|appDataPtr4=").append(ref);
                } else {
                    reader.out.append(",").append(reader.read(i, 51, 2));
                }
            } else {
                ref = reader.read(i, PropertyAccess.PID.TABLE_REFERENCE, 4);
                reader.out.append(",").append(ref);
            }
            if ("01".equals(loaded) && key.equals(expectedKeys[i])) refs[i] = ref;
        }
        if (sample) {
            // First profile only. Never accept an address or a size from a file or the UI.
            if (!systemB07 || !"0337".equals(manufacturer) || !"0337008100".equals(program))
                reader.out.append("|sample=PROFILE");
            else if (!"00001002".equals(refs[1]) || !"0000157C".equals(refs[2])
                    || !"0000206E".equals(refs[3]) || !"00002298".equals(refs[4]))
                reader.out.append("|sample=LAYOUT");
            else reader.samplePir();
        }
        if (reader.expired) reader.out.append("|partial=1");
        return reader.out.toString();
    }

    private static final class DetailReader {
        private final ManagementClient management;
        private final IndividualAddress target;
        private final long start = System.nanoTime();
        private final StringBuilder out = new StringBuilder();
        private boolean expired;

        DetailReader(ManagementClient management, IndividualAddress target) {
            this.management = management;
            this.target = target;
        }

        void add(String key, int index, int pid, int size) throws InterruptedException {
            out.append("|").append(key).append("=").append(read(index, pid, size));
        }

        private void samplePir() throws InterruptedException {
            out.append("|sample=PIR");
            try (Destination d = management.createDestination(target, true)) {
                sampleTable(d, "ga", 0x1002, 2, 700, 32);
                sampleTable(d, "links", 0x157c, 4, 700, 32);
                sampleTable(d, "objects", 0x206e, 2, 276, 6);
                out.append("|params=").append(block(d, 0x2298, 12));
            }
        }

        private void sampleTable(Destination d, String name, int base, int stride, int max, int limit)
                throws InterruptedException {
            String head = block(d, base, 2);
            out.append("|").append(name).append("=").append(head);
            if (head.length() != 4) return;
            int count = Integer.parseInt(head, 16);
            if (count > max) { out.append(",RANGE"); return; }
            int bytes = Math.min(count, limit) * stride;
            for (int offset = 0; offset < bytes; offset += 12) {
                int length = Math.min(12, bytes - offset);
                String chunk = block(d, base + 2 + offset, length);
                out.append(",").append(chunk);
                if (chunk.length() != 2 * length) break;
            }
        }

        private String block(Destination d, int address, int size) throws InterruptedException {
            if (System.nanoTime() - start >= 20_000_000_000L) {
                expired = true;
                return "?";
            }
            try {
                byte[] data = management.readMemory(d, address, size);
                return data != null && data.length == size ? hex(data).replace(" ", "") : "?";
            } catch (KNXException unavailable) {
                return "?";
            }
        }

        String read(int index, int pid, int size) throws InterruptedException {
            if (System.nanoTime() - start >= 20_000_000_000L) {
                expired = true;
                return "?";
            }
            try (Destination d = management.createDestination(target, true)) {
                byte[] value = management.readProperty(d, index, pid, 1, 1);
                return value != null && value.length == size ? hex(value).replace(" ", "") : "?";
            } catch (KNXException unavailable) {
                return "?";
            }
        }
    }

    private static void handleProgrammingMode(
            ManagementClientImpl management,
            String[] parts) throws Exception {
        if (parts.length < 3) {
            throw new IllegalArgumentException(
                    "usage: PROGMODE|READ|address or PROGMODE|TOGGLE|address or PROGMODE|WRITE|address|0|1");
        }
        String action = parts[1].toUpperCase();
        IndividualAddress target = new IndividualAddress(parts[2]);
        try (Destination destination = management.createDestination(target, true)) {
            int before = programmingMode(management, destination);
            int after = before;
            if ("READ".equals(action)) {
                // Read-only command; no property write.
            }
            else if ("TOGGLE".equals(action)) {
                after = before == 0 ? 1 : 0;
            }
            else if ("WRITE".equals(action) && parts.length >= 4) {
                after = "1".equals(parts[3]) ? 1 : 0;
            }
            else {
                throw new IllegalArgumentException("unknown PROGMODE action " + action);
            }
            if (!"READ".equals(action)) {
                management.writeProperty(
                        destination,
                        0,
                        PropertyAccess.PID.PROGMODE,
                        1,
                        1,
                        new byte[] { (byte) after });
                Thread.sleep(250);
                after = programmingMode(management, destination);
            }
            System.out.println(
                    "PROGMODE|" + target + "|" + before + "|" + after + "|" + action);
            System.out.flush();
        }
    }

    private static void handleRestart(
            ManagementClientImpl management,
            String[] parts) throws Exception {
        if (parts.length < 2) {
            throw new IllegalArgumentException("usage: RESTART|individualAddress");
        }
        IndividualAddress target = new IndividualAddress(parts[1]);
        // A restart makes the target drop any connection-oriented transport session.
        // Waiting for that disconnect can consume the transport timeout (8-16 s on
        // some interfaces) and blocks every queued group command in this backend.
        // The standard restart service is connectionless, so use a connectionless
        // destination and return as soon as the restart request has been sent.
        try (Destination destination = management.createDestination(target, false)) {
            management.restart(destination);
            System.out.println("RESTART|" + target + "|OK");
            System.out.flush();
        }
    }

    private static int programmingMode(
            ManagementClientImpl management,
            Destination destination) throws Exception {
        byte[] value = management.readProperty(
                destination,
                0,
                PropertyAccess.PID.PROGMODE,
                1,
                1);
        if (value.length == 0) {
            throw new IllegalStateException("empty programming-mode response");
        }
        return value[value.length - 1] & 1;
    }

    private static String read(
            ProcessCommunicatorImpl process,
            GroupAddress address,
            String dpt) throws Exception {
        if (dpt.startsWith("1.")) {
            return process.readBool(address) ? "true" : "false";
        }
        if (dpt.startsWith("9.")) {
            return Double.toString(process.readFloat(address));
        }
        if (dpt.startsWith("7.") || dpt.startsWith("8.")) {
            // readUnsigned() is hard-wired to the 8-bit translator in
            // Calimero 2.6 and rejects the valid 2-byte APDU as length 4.
            // Use a 2-byte DPT datapoint so readFromGroup expects the
            // correct response length.
            StateDP rawDp = new StateDP(address, "7.001");
            String rawText = process.read(rawDp);
            int raw = Integer.parseInt(rawText.trim());
            return dpt.startsWith("8.")
                    ? Integer.toString((short) raw)
                    : Integer.toString(raw);
        }
        if (dpt.startsWith("5.")
                || dpt.startsWith("6.")
                || dpt.startsWith("7.")
                || dpt.startsWith("12.")
                || dpt.startsWith("13.")
                || dpt.startsWith("14.")
                || dpt.startsWith("17.")
                || dpt.startsWith("18.")
                || dpt.startsWith("20.")) {
            return Integer.toString(process.readUnsigned(address, dpt));
        }
        throw new IllegalArgumentException("read not supported for DPT " + dpt);
    }

    private static byte[] encodeValue(String dpt, String value) throws Exception {
        if (dpt.startsWith("1.")) {
            boolean enabled = "1".equals(value)
                    || "true".equalsIgnoreCase(value)
                    || "on".equalsIgnoreCase(value);
            return new byte[] { (byte) (enabled ? 1 : 0) };
        }
        if (dpt.startsWith("5.")) {
            double raw = Double.parseDouble(value);
            int encoded = dpt.startsWith("5.001")
                    ? (int) Math.round(raw * 255.0 / 100.0)
                    : (int) Math.round(raw);
            return new byte[] { (byte) encoded };
        }
        if (dpt.startsWith("9.")) {
            DPTXlator2ByteFloat translator = new DPTXlator2ByteFloat(dpt);
            translator.setValue(Double.parseDouble(value));
            return translator.getData();
        }
        if (dpt.startsWith("17.")) {
            DPTXlatorSceneNumber translator = new DPTXlatorSceneNumber(dpt);
            translator.setValue(Integer.parseInt(value));
            return translator.getData();
        }
        if (dpt.startsWith("18.")) {
            DPTXlatorSceneControl translator = new DPTXlatorSceneControl(dpt);
            translator.setValue(value);
            return translator.getData();
        }
        long number = Long.parseLong(value);
        if (dpt.startsWith("7.")
                || dpt.startsWith("8.")
                || dpt.startsWith("12.")
                || dpt.startsWith("13.")
                || dpt.startsWith("14.")) {
            return new byte[] { (byte) (number >> 8), (byte) number };
        }
        if (number >= 0 && number <= 0xff) {
            return new byte[] { (byte) number };
        }
        if (number >= 0 && number <= 0xffff) {
            return new byte[] { (byte) (number >> 8), (byte) number };
        }
        return new byte[] {
            (byte) (number >> 24), (byte) (number >> 16),
            (byte) (number >> 8), (byte) number
        };
    }

    private static void write(
            ProcessCommunicatorImpl process,
            GroupAddress address,
            byte[] data,
            String dpt) throws Exception {
        if (dpt.startsWith("1.")) {
            process.write(address, (data[0] & 1) != 0);
        }
        else if (dpt.startsWith("2.")) {
            DPTXlator1BitControlled translator = new DPTXlator1BitControlled(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("3.")) {
            DPTXlator3BitControlled translator = new DPTXlator3BitControlled(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("5.")) {
            DPTXlator8BitUnsigned translator = new DPTXlator8BitUnsigned(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("9.")) {
            DPTXlator2ByteFloat translator = new DPTXlator2ByteFloat(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("7.") || dpt.startsWith("8.")) {
            // Keep the raw 16-bit payload; 7.001 is used only as a
            // 2-byte wire container.  DPT 8 signed reinterpretation is
            // performed by the receiver when displaying the value.
            DPTXlator2ByteUnsigned translator =
                    new DPTXlator2ByteUnsigned(DPTXlator2ByteUnsigned.DPT_VALUE_2_UCOUNT);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("17.")) {
            DPTXlatorSceneNumber translator = new DPTXlatorSceneNumber(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.startsWith("18.")) {
            DPTXlatorSceneControl translator = new DPTXlatorSceneControl(dpt);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else if (dpt.equals("20.102")) {
            DPTXlator8BitEnum translator =
                    new DPTXlator8BitEnum(DPTXlator8BitEnum.DptHvacMode);
            translator.setData(data, 0);
            process.write(address, translator);
        }
        else {
            int value = 0;
            for (byte item : data) {
                value = (value << 8) | (item & 0xff);
            }
            process.write(address, value, dpt);
        }
    }

    private static String escape(String value) {
        return value == null ? "" : value.replace("|", "/").replace("\r", " ").replace("\n", " ");
    }

    private static String serviceName(byte[] payload) {
        if (payload == null || payload.length < 2) {
            return "Group";
        }
        switch (payload[1] & 0xc0) {
            case 0x00:
                return "GroupValueRead";
            case 0x40:
                return "GroupValueResponse";
            case 0x80:
                return "GroupValueWrite";
            default:
                return "Group";
        }
    }

    private static String hex(byte[] data) {
        if (data == null || data.length == 0) {
            return "";
        }
        StringBuilder text = new StringBuilder(data.length * 3);
        for (int i = 0; i < data.length; i++) {
            if (i > 0) {
                text.append(' ');
            }
            int value = data[i] & 0xff;
            if (value < 0x10) {
                text.append('0');
            }
            text.append(Integer.toHexString(value).toUpperCase());
        }
        return text.toString();
    }
}
