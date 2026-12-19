import java.nio.file.*;
import java.time.*;
import java.util.*;
import java.util.concurrent.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.cemi.CEMILData;
import tuwien.auto.calimero.link.*;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Narrow PIR commissioning entry point shared by the bench script and parameter editor. */
public final class PirCycleTrial {
    static final IndividualAddress TARGET = new IndividualAddress(1, 1, 1);
    static final IndividualAddress TOOL = new IndividualAddress(1, 0, 65);
    static final String BASE = "1.1.1|07B0|0337|0|serial=FFFFFFFFFFFF|order=30303030303030303430"
        + "|hardware=0037FFFFFF01|apdu=0037|application4=01,0337008100,01,?|appDataPtr4=00002298"
        + "|address1=01,00001002|association2=01,0000157C|groupObject3=01,0000206E"
        + "|sample=PIR|ga=0001,0001|links=0001,00010001|objects=0114,4F0000004B0800004B080000"
        + "|params=0A1E01F0FFF0FFFFFFFFFFFF";
    static final String CHANGED = BASE.replace("params=0A1E", "params=0A0F");
    static final int P2 = 0x2299;
    record Hit(Instant time, long tick) {}
    static final BlockingQueue<Hit> hits = new LinkedBlockingQueue<>();

    static void log(String s) { System.out.println(OffsetDateTime.now() + " " + s); }
    static void require(boolean ok, String reason) {
        if (!ok) throw new IllegalStateException(reason);
    }

    static String snapshot(ManagementClient mc, String phase) throws Exception {
        String s = CalimeroGroupMonitor.deviceInfo(mc, TOOL, "1.1.1", true, true);
        log(phase + " " + s);
        require(s.startsWith(BASE.substring(0,BASE.indexOf("|ga="))) &&
            s.matches(".*[|]params=[A-F0-9]{24}"), "sample outside approved PIR profile");
        return s;
    }

    static byte[] parameters(String info) {
        return HexFormat.of().parseHex(info.substring(info.indexOf("|params=")+8));
    }

    static void change(ManagementClient mc, int from, int to, Path backup) throws Exception {
        change(mc,from,to,backup,from==30 ? BASE : CHANGED);
    }
    static void change(ManagementClient mc, int from, int to, Path backup,String info) throws Exception {
        require((from == 30 && to == 15) || (from == 15 && to == 30), "invalid transition");
        try (Destination d = mc.createDestination(TARGET, true)) {
            byte[] b = mc.readMemory(d, P2 - 1, 12);
            byte[] expected = parameters(info);
            require((expected[1]&255)==from, "cycle changed since preview; read again");
            require(Arrays.equals(b, expected), "profile changed before write");
            Files.writeString(backup, info + "\n", StandardOpenOption.CREATE_NEW);
            log("BACKUP " + backup + " P2=" + from);
            log("WRITE P2 " + from + " -> " + to);
            mc.writeMemory(d, P2, new byte[] {(byte)to});
            Thread.sleep(500);
            byte[] after = mc.readMemory(d, P2 - 1, 12);
            log("READBACK " + HexFormat.of().withUpperCase().formatHex(after));
            expected[1] = (byte) to;
            require(Arrays.equals(after, expected), "readback mismatch; no replay");
        }
    }

    static void listen(KNXNetworkLinkUsb link) {
        listen(link,1);
    }
    static void listen(KNXNetworkLinkUsb link,int address) {
        link.addLinkListener(new NetworkLinkListener() {
            public void indication(FrameEvent ev) {
                if (!(ev.getFrame() instanceof CEMILData frame) || !TARGET.equals(frame.getSource())
                    || !(frame.getDestination() instanceof GroupAddress ga) || ga.getRawAddress() != address
                    || !Arrays.equals(frame.getPayload(), new byte[]{0, (byte)0x81})) return;
                hits.offer(new Hit(Instant.now(), System.nanoTime()));
            }
        });
    }

    static void observe(int expected) throws Exception {
        observe(expected,1);
    }
    static void observe(int expected,int address) throws Exception {
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(105);
        Hit last = null;
        int count = 0, good = 0;
        while (System.nanoTime() < deadline && count < 6) {
            Hit h = hits.poll(Math.max(0, deadline - System.nanoTime()), TimeUnit.NANOSECONDS);
            if (h == null) break;
            long ms = last == null ? 0 : Math.round((h.tick - last.tick) / 1e6);
            log("RX " + h.time + " 1.1.1 -> "+new GroupAddress(address)+" GroupValueWrite 00 81 interval_ms=" + ms);
            if (last != null) good = Math.abs(ms - 1000L * expected) <= 500 ? good + 1 : 0;
            last = h;
            count++;
            if (good >= 2) { log("PASS consecutive intervals, cycle=" + expected); return; }
            if (count >= 3 && good == 0) break;
        }
        throw new IllegalStateException("cycle not confirmed");
    }

    public static void main(String[] args) throws Exception {
        require(args.length == 2 && Set.of("read","observe","apply15","restore30").contains(args[0]), "invalid mode");
        String mode = args[0];
        try(var link=KitUsb.open(TOOL);
             var mc = new ManagementClientImpl(link)) {
            mc.responseTimeout(Duration.ofSeconds(3));
            String info=snapshot(mc, "BEFORE");
            int before=parameters(info)[1]&255;
            log("CURRENT " + before);
            if (mode.equals("read")) return;
            int at=info.indexOf("|ga=0001,");
            require(at>0 && info.contains("|links=0001,00010001|objects=0114,4F00"),"sample outside approved PIR profile");
            int ga=Integer.parseInt(info.substring(at+9,at+13),16);
            require(ga>0 && (before==15 || before==30),"sample outside approved PIR profile");
            listen(link,ga);
            log("GROUP_TARGET "+new GroupAddress(ga));
            int goal = mode.equals("observe") ? before : mode.equals("restore30") ? 30 : 15;
            if (!mode.equals("observe")) {
                require(before != goal, "cycle changed since preview; read again");
                change(mc, before, goal, Path.of(args[1]),info);
            }
            int pos=info.indexOf("|params=")+10;
            require(snapshot(mc, "AFTER").equals(info.substring(0,pos)+String.format("%02X",goal)+info.substring(pos+2)), "postcheck failed");
            log("CHECKED " + goal);
            hits.clear();
            observe(goal,ga);
        }
    }
}
