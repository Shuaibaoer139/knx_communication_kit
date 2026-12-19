import java.nio.file.*;
import java.time.*;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** M-0337 0081-00, System B, relative application segment 4 only. */
public final class PirParameters {
    static final int START = 0x2298, LENGTH = 4096, CHUNK = 12;
    static final IndividualAddress TARGET = PirCycleTrial.TARGET, TOOL = PirCycleTrial.TOOL;

    static void check(boolean ok,String text) {
        if (!ok) throw new IllegalStateException(text);
    }

    static String identify(ManagementClient mc) throws Exception {
        String info = CalimeroGroupMonitor.deviceInfo(mc, TOOL, TARGET.toString(), true, true);
        String prefix = PirCycleTrial.BASE.split("serial=")[0];
        check(info.startsWith(prefix) && info.contains("|order=30303030303030303430|hardware=0037FFFFFF01|")
            && info.contains("|application4=01,0337008100,01,?|appDataPtr4=00002298|")
            && info.contains("|sample=PIR|") && !info.contains("|partial="), "PROFILE_MISMATCH");
        return info;
    }

    static byte[] block(ManagementClient mc, Destination d, int offset, int count) throws Exception {
        check(offset >= 0 && offset <= LENGTH - count && count > 0 && count <= CHUNK, "OFFSET");
        byte[] data = mc.readMemory(d, START + offset, count);
        check(data != null && data.length == count, "SHORT_READ offset=" + offset);
        return data;
    }

    static byte[] capture(ManagementClient mc, String id) throws Exception {
        System.out.println("IDENTITY " + id);
        byte[] bytes=new byte[LENGTH];
        try (Destination d=mc.createDestination(TARGET,true)) {
            for (int pos=0;pos<LENGTH;pos+=CHUNK) {
                int size=Math.min(CHUNK,LENGTH-pos);
                byte[] b=block(mc,d,pos,size);
                System.arraycopy(b,0,bytes,pos,size);
                if (pos%240==0 || pos+size==LENGTH) System.out.println("PROGRESS " + (pos+size));
            }
        }
        check(id.contains("|params=" + HexFormat.of().withUpperCase().formatHex(bytes,0,12)), "BASELINE_CHANGED");
        return bytes;
    }

    static byte[] readTable(ManagementClient mc,Destination d,int base,int capacity,int stride) throws Exception {
        byte[] header=mc.readMemory(d,base,2);
        check(header!=null && header.length==2,"SHORT_TABLE_HEADER");
        int count=((header[0]&255)<<8)|(header[1]&255);
        check(count<=capacity,"BAD_TABLE_COUNT");
        byte[] out=Arrays.copyOf(header,2+count*stride);
        for(int i=2;i<out.length;i+=CHUNK) {
            int size=Math.min(CHUNK,out.length-i);
            byte[] bytes=mc.readMemory(d,base+i,size);
            check(bytes!=null && bytes.length==size,"SHORT_TABLE_READ");
            System.arraycopy(bytes,0,out,i,size);
        }
        return out;
    }

    static byte[] tables(ManagementClient mc) throws Exception {
        var all=new java.io.ByteArrayOutputStream();
        try(Destination d=mc.createDestination(TARGET,true)) {
            all.write(readTable(mc,d,0x1002,700,2));
            all.write(readTable(mc,d,0x157c,700,4));
            all.write(readTable(mc,d,0x206e,276,2));
        }
        return all.toByteArray();
    }

    static List<int[]> ranges(byte[] before,byte[] target) {
        check(before.length==LENGTH && target.length==LENGTH,"BAD_LENGTH");
        List<int[]> changes=new ArrayList<>();
        for(int pos=0;pos<LENGTH;) {
            if(before[pos]==target[pos]) { pos++; continue; }
            int from=pos++;
            while(pos<LENGTH && pos-from<CHUNK && before[pos]!=target[pos]) pos++;
            changes.add(new int[]{from,pos-from});
        }
        return changes;
    }

    static void apply(ManagementClient mc,byte[] before,byte[] target,Path prefix) throws Exception {
        var changes=ranges(before,target);
        check(!changes.isEmpty(),"NO_DIFF");
        Files.write(Path.of(prefix+".backup.bin"),before,StandardOpenOption.CREATE_NEW);
        System.out.println("BACKUP " + prefix + ".backup.bin");
        try (Destination d=mc.createDestination(TARGET,true)) {
            for (int[] range:changes) {
                int pos=range[0], len=range[1];
                byte[] old=Arrays.copyOfRange(before,pos,pos+len), value=Arrays.copyOfRange(target,pos,pos+len);
                check(Arrays.equals(block(mc,d,pos,len),old),"STALE offset="+pos);
                System.out.println("WRITING " + pos + " " + len);
                mc.writeMemory(d,START+pos,value);
                Thread.sleep(250);
                check(Arrays.equals(block(mc,d,pos,len),value),"VERIFY_FAILED offset="+pos);
                System.out.println("VERIFIED " + pos + " " + len);
            }
        }
    }

    static String identity(String s) {
        int start=s.indexOf("|params=");
        check(start>0 && !s.contains("?|address") && !s.contains("RANGE") &&
            !s.contains(",?|links") && !s.contains(",?|objects") && !s.contains(",?|params"),"BAD_IDENTITY");
        return s.substring(0,start);
    }

    static void run(ManagementClient mc,boolean write,Path prefix) throws Exception {
        String id=identify(mc);
        String profile=identity(id);
        if(write) {
            check(profile.equals(Files.readString(Path.of(prefix+".expected")).trim()),"PROFILE_CHANGED");
        }
        System.out.println("PHASE BEFORE");
        byte[] bindings=tables(mc);
        Files.write(Path.of(prefix+".tables"),bindings,StandardOpenOption.CREATE_NEW);
        if(write) check(Arrays.equals(bindings,Files.readAllBytes(Path.of(prefix+".expected-tables"))),"TABLES_CHANGED");
        byte[] before=capture(mc,id);
        Files.writeString(Path.of(prefix+".identity"),profile,StandardOpenOption.CREATE_NEW);
        Files.write(Path.of(prefix+".before.bin"),before,StandardOpenOption.CREATE_NEW);
        byte[] output=before;
        boolean verifyCycle=false;
        if (write) {
            byte[] baseline=Files.readAllBytes(Path.of(prefix+".base.bin"));
            byte[] target=Files.readAllBytes(Path.of(prefix+".target.bin"));
            check(Arrays.equals(before,baseline),"BASELINE_CHANGED");
            verifyCycle=target.length==LENGTH && before[1]!=target[1]
                && (target[1]==15 || target[1]==30) && profile.contains("|ga=0001,0001|links=0001,00010001|");
            check(profile.equals(identity(identify(mc))),"PROFILE_CHANGED");
            check(Arrays.equals(bindings,tables(mc)),"TABLES_CHANGED");
            apply(mc,before,target,prefix);
            PirCycleTrial.hits.clear();
            System.out.println("PHASE AFTER");
            String id2=identify(mc);
            check(profile.equals(identity(id2)),"PROFILE_CHANGED");
            output=capture(mc,id2);
            Files.write(Path.of(prefix+".after.bin"),output,StandardOpenOption.CREATE_NEW);
            check(Arrays.equals(output,target),"POSTCHECK_FAILED");
        }
        check(profile.equals(identity(identify(mc))),"PROFILE_CHANGED");
        check(Arrays.equals(bindings,tables(mc)),"TABLES_CHANGED");
        Files.write(Path.of(prefix+".result.bin"),output,StandardOpenOption.CREATE_NEW);
        System.out.println("COMPLETE " + output.length);
        if(verifyCycle) {
            System.out.println("LISTEN " + output[1]);
            PirCycleTrial.observe(output[1]);
        }
    }

    public static void main(String[] args) throws Exception {
        check(args.length==2 && Set.of("read","apply","tables").contains(args[0]),"invalid operation");
        try(var link=KitUsb.open(TOOL);
             var mc=new ManagementClientImpl(link)) {
            mc.responseTimeout(Duration.ofSeconds(3));
            if(args[0].equals("tables")) {
                String id=identity(identify(mc));
                byte[] image=tables(mc);
                check(id.equals(identity(identify(mc))),"PROFILE_CHANGED");
                Files.write(Path.of(args[1]),image,StandardOpenOption.CREATE_NEW);
                System.out.println("TABLES " + image.length);
                return;
            }
            PirCycleTrial.listen(link);
            run(mc,args[0].equals("apply"),Path.of(args[1]));
        }
    }
}
