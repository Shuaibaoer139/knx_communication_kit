import java.lang.reflect.Proxy;
import tuwien.auto.calimero.IndividualAddress;
import tuwien.auto.calimero.KNXTimeoutException;
import tuwien.auto.calimero.mgmt.ManagementClient;
import tuwien.auto.calimero.mgmt.PropertyAccess;

public class DeviceInfoTest {
    private static final IndividualAddress tool = new IndividualAddress(1, 0, 65);
    private static ManagementClient stub(String mode) {
        return stub(mode, null);
    }

    private static ManagementClient stub(String mode, byte[] memory) {
        return (ManagementClient) Proxy.newProxyInstance(ManagementClient.class.getClassLoader(),
            new Class<?>[] { ManagementClient.class }, (obj, method, args) -> {
                switch (method.getName()) {
                    case "createDestination":
                        if (!args[0].toString().equals("1.1.1")) throw new AssertionError("wrong target");
                        return null; // no real link
                    case "readDeviceDesc":
                        if ((int)args[1] != 0) throw new AssertionError("not DD0");
                        if (mode.equals("timeout")) throw new KNXTimeoutException("timeout");
                        if (mode.equals("invalid")) return new byte[] { 7 };
                        return new byte[] { 7, (byte)0xb0 };
                    case "readMemory":
                        if (memory == null) throw new AssertionError("unexpected memory request");
                        int offset = (int)args[1] - 0x1000;
                        int size = (int)args[2];
                        if (size < 1 || size > 12 || offset < 2 || offset + size > memory.length)
                            throw new AssertionError("out of bounds");
                        if (mode.equals("pir-failed") && offset == 4) throw new KNXTimeoutException("timeout");
                        return java.util.Arrays.copyOfRange(memory, offset, offset + size);
                    case "readProperty":
                        if (mode.startsWith("pir") && (int)args[1] != 0) {
                            int index = (int)args[1], pid = (int)args[2];
                            if (pid == 1) return new byte[] {0, new byte[] {0, 1, 2, 9, 3}[index]};
                            if (pid == 5 || (index == 4 && pid == 6)) return new byte[] {1};
                            if (index == 4 && pid == 13) return new byte[] {3, 0x37, 0, (byte)0x81, 0};
                            if (pid == 7) {
                                if (index == 4 && mode.equals("pir-short")) return new byte[] {1, 2};
                                int ptr = new int[] {0, 0x1002, 0x157C, 0x206E, memory == null ? 0x12345678 : 0x2298}[index];
                                return java.nio.ByteBuffer.allocate(4).putInt(ptr).array();
                            }
                            throw new AssertionError("unexpected index/PID " + index + "/" + pid);
                        }
                        if (mode.startsWith("pir") && (int)args[2] != 12 && (int)args[2] != 54) {
                            return switch ((int)args[2]) {
                                case 11 -> new byte[] {-1,-1,-1,-1,-1,-1};
                                case 15 -> "0000000040".getBytes(java.nio.charset.StandardCharsets.US_ASCII);
                                case 78 -> new byte[] {0,0x37,-1,-1,-1,1};
                                case 56 -> new byte[] {0,55};
                                default -> throw new AssertionError("unexpected device PID " + args[2]);
                            };
                        }
                        if (mode.startsWith("detail")) {
                            int index = (int) args[1];
                            int pid = (int) args[2];
                            if ((int)args[3] != 1 || (int)args[4] != 1) throw new AssertionError("range");
                            if (index == 0) return switch (pid) {
                                case 12 -> new byte[] {0, 1};
                                case 54 -> new byte[] {0};
                                case 11 -> new byte[] { 3, 0x37, 0, 0, 0, 1 };
                                case 15 -> "0000000040".getBytes(java.nio.charset.StandardCharsets.US_ASCII);
                                case 78 -> new byte[6];
                                case 56 -> new byte[] { 0, 55 };
                                case 13 -> new byte[] { 3, 0x37, 0, 1, 2 };
                                default -> throw new AssertionError("unexpected device PID " + pid);
                            };
                            if (pid == 1) return new byte[] { 0, new byte[] {0, 9, 3, 1, 2}[index] };
                            if (pid == 5) return new byte[] {1};
                            if (index == 2) return switch (pid) {
                                case 13 -> new byte[] {3, 0x37, 0, (byte)0x81, 0};
                                case 6 -> new byte[] {1};
                                case 51 -> new byte[] {0x10, 0};
                                default -> throw new AssertionError("unexpected application PID " + pid);
                            };
                            if (pid == 7) {
                                if (index == 4) throw new KNXTimeoutException("no table reference");
                                if (index == 1) return new byte[1];
                                return new byte[] {0, 0, 1, 0};
                            }
                            throw new AssertionError("unexpected table PID");
                        }
                        if ((int)args[1] != 0 || (int)args[3] != 1 || (int)args[4] != 1)
                            throw new AssertionError("wrong property range");
                        if ((int)args[2] == PropertyAccess.PID.MANUFACTURER_ID) {
                            if (mode.equals("missing")) throw new KNXTimeoutException("no response");
                            return new byte[] { 3, 0x37 };
                        }
                        if ((int)args[2] == PropertyAccess.PID.PROGMODE)
                            return mode.equals("empty") ? new byte[0] : new byte[] { 1 };
                    default: throw new AssertionError("unexpected operation: " + method.getName());
                }
            });
    }

    private static void check(String mode, String expected) throws Exception {
        String result = CalimeroGroupMonitor.deviceInfo(stub(mode), tool, "1.1.1", false);
        if (!expected.equals(result)) throw new AssertionError(result);
    }

    public static void main(String[] args) throws Exception {
        check("ok", "1.1.1|07B0|0337|1");
        check("missing", "1.1.1|07B0|?|1");
        check("empty", "1.1.1|07B0|0337|?");
        try { check("invalid", ""); throw new AssertionError(); } catch (IllegalStateException expected) {}
        try { check("timeout", ""); throw new AssertionError(); } catch (KNXTimeoutException expected) {}
        try {
            CalimeroGroupMonitor.deviceInfo(stub("ok"), tool, "1.0.65", false);
            throw new AssertionError();
        } catch (IllegalArgumentException expected) {}
        String detail = CalimeroGroupMonitor.details(stub("detail"), new IndividualAddress("1.1.1"), "0012");
        String expected = "|serial=033700000001|order=30303030303030303430|hardware=000000000000"
            + "|apdu=0037|deviceVersion=0337000102|association4=01,?|groupObject1=01,?"
            + "|application2=01,0337008100,01,1000|address3=01,00000100";
        if (!detail.equals(expected)) throw new AssertionError(detail);
        for (String mode : new String[] {"pir", "pir-short"}) {
            String reading = CalimeroGroupMonitor.deviceInfo(stub(mode), tool, "1.1.1", true);
            String ptr = mode.equals("pir") ? "12345678" : "?"; // synthetic pointer
            if (!reading.contains("|application4=01,0337008100,01,?|appDataPtr4=" + ptr + "|")
                    || !reading.endsWith("|address1=01,00001002|association2=01,0000157C|groupObject3=01,0000206E"))
                throw new AssertionError(reading);
        }
        if (args.length == 1) {
            byte[] memory = java.nio.file.Files.readAllBytes(java.nio.file.Path.of(args[0]));
            System.out.println("INFO|offline|" + CalimeroGroupMonitor.deviceInfo(stub("pir", memory), tool, "1.1.1", true, true));
            return;
        }
        byte[] image = new byte[0x1300];
        java.nio.ByteBuffer buffer = java.nio.ByteBuffer.wrap(image);
        buffer.putShort(2, (short)2).putInt(4, 0x00010609).putShort(0x57c, (short)1)
            .putInt(0x57e, 0x000200f7).putShort(0x106e, (short)276);
        String sample = CalimeroGroupMonitor.deviceInfo(stub("pir", image), tool, "1.1.1", true, true);
        if (!sample.contains("|sample=PIR|ga=0002,00010609|links=0001,000200F7|objects=0114,")
                || !sample.endsWith("|params=000000000000000000000000")) throw new AssertionError(sample);
        String failed = CalimeroGroupMonitor.deviceInfo(stub("pir-failed", image), tool, "1.1.1", true, true);
        if (!failed.contains("|ga=0002,?|links=0001,000200F7")) throw new AssertionError(failed);
        buffer.putShort(2, (short)701);
        if (!CalimeroGroupMonitor.deviceInfo(stub("pir", image), tool, "1.1.1", true, true)
                .contains("|ga=02BD,RANGE|")) throw new AssertionError("range");
        if (!CalimeroGroupMonitor.deviceInfo(stub("pir"), tool, "1.1.1", true, true)
                .endsWith("|sample=LAYOUT")) throw new AssertionError("layout");
        if (!CalimeroGroupMonitor.deviceInfo(stub("detail"), tool, "1.1.1", true, true)
                .endsWith("|sample=PROFILE")) throw new AssertionError("profile");
        CalimeroGroupMonitor.deviceInfo(stub("pir", null), tool, "1.1.1", true, false);
        System.out.println("DEVICE_INFO=PASS (15 cases, simulated transport)");
    }
}
