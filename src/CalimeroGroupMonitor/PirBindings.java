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

/** PIR address replacement with unchanged table counts, associations and descriptors. */
public final class PirBindings {
    static final IndividualAddress TARGET=PirCycleTrial.TARGET;
    record Event(Instant time,int address){}
    static final BlockingQueue<Event> traffic=new LinkedBlockingQueue<>();
    static void check(boolean ok,String message){if(!ok) throw new IllegalStateException(message);}
    static int word(byte[] data,int offset){return ((data[offset]&255)<<8)|(data[offset+1]&255);}
    static void log(String s){System.out.println(OffsetDateTime.now()+" "+s);}

    static void listen(KNXNetworkLinkUsb link) {
        link.addLinkListener(new NetworkLinkListener(){
            public void indication(FrameEvent event) {
                if(event.getFrame() instanceof CEMILData frame && frame.getSource().equals(TARGET)
                        && frame.getDestination() instanceof GroupAddress ga
                        && Arrays.equals(frame.getPayload(),new byte[]{0,(byte)0x81}))
                    traffic.offer(new Event(Instant.now(),ga.getRawAddress()));
            }
        });
    }

    static void verifyTraffic(int expected,int previous,int seconds) throws InterruptedException {
        long end=System.nanoTime()+TimeUnit.SECONDS.toNanos(3L*seconds+8);
        Instant first=null;
        while(System.nanoTime()<end) {
            Event event=traffic.poll(Math.max(1,end-System.nanoTime()),TimeUnit.NANOSECONDS);
            if(event==null)break;
            if(event.address!=expected && event.address!=previous)continue;
            log("GROUP "+event.time+" 1.1.1 "+new GroupAddress(event.address)+" 00 81");
            check(event.address==expected,"OLD_GROUP_STILL_ACTIVE");
            if(first!=null) {
                long elapsed=Duration.between(first,event.time).toMillis();
                if(Math.abs(elapsed-seconds*1000L)<=600) {log("TIMING_OK "+elapsed);return;}
            }
            first=event.time;
        }
        throw new IllegalStateException("GROUP_TIMING_UNCONFIRMED");
    }

    static int singleIndex(byte[] before,byte[] target) {
        check(before.length>=10 && target.length==before.length,"TABLE_SIZE");
        int count=word(before,0);
        check(count>0 && count<=700 && before.length>=6+count*2,"ADDRESS_COUNT");
        int index=-1;
        for(int i=1;i<=count;i++) {
            check(i==1 || word(target,i*2)>word(target,i*2-2),"ADDRESS_ORDER");
            check(word(target,i*2)>0,"ADDRESS_ZERO");
            if(word(before,i*2)!=word(target,i*2)){check(index<0,"MORE_THAN_ONE");index=i;}
        }
        check(index>0,"NO_CHANGE");
        for(int i=0;i<before.length;i++) if(i!=2*index && i!=2*index+1)check(before[i]==target[i],"OTHER_CHANGE");
        return index;
    }

    static void replace(ManagementClient mc,byte[] before,byte[] target) throws Exception {
        int index=singleIndex(before,target);
        int offset=2*index;
        int address=0x1002+offset;
        byte[] old=Arrays.copyOfRange(before,offset,offset+2), value=Arrays.copyOfRange(target,offset,offset+2);
        try(Destination d=mc.createDestination(TARGET,true)){
            check(Arrays.equals(old,mc.readMemory(d,address,2)),"STALE_ADDRESS");
            log("WRITE_GA "+new GroupAddress(word(before,offset))+" -> "+new GroupAddress(word(target,offset)));
            mc.writeMemory(d,address,value);
            Thread.sleep(450);
            check(Arrays.equals(value,mc.readMemory(d,address,2)),"GA_READBACK_FAILED");
            traffic.clear();
        }
        check(Arrays.equals(target,PirParameters.tables(mc)),"TABLE_VERIFY_FAILED");
        log("TABLES_VERIFIED "+target.length);
    }

    static void roundtrip(ManagementClient mc,Path folder) throws Exception {
        String id=PirParameters.identify(mc);
        check(PirCycleTrial.BASE.equals(id),"BASELINE_CHANGED");
        byte[] before=PirParameters.tables(mc);
        check(before.length==564 && word(before,0)==1 && word(before,2)==1 && word(before,4)==1
                && word(before,6)==1 && word(before,8)==1 && word(before,10)==276,"UNEXPECTED_LINKS");
        Files.createDirectories(folder);
        Files.write(folder.resolve("before.tables"),before,StandardOpenOption.CREATE_NEW);
        Files.writeString(folder.resolve("before.info"),id,StandardOpenOption.CREATE_NEW);
        byte[] test=before.clone();test[3]=2;
        singleIndex(before,test);
        log("BASELINE_VERIFIED "+folder);
        try {
            replace(mc,before,test);
            Files.write(folder.resolve("temporary.tables"),test,StandardOpenOption.CREATE_NEW);
            verifyTraffic(2,1,30);
        } finally {
            log("RESTORE_CHECK");
            String state=PirParameters.identify(mc);
            check(state.equals(id)||state.equals(id.replace("|ga=0001,0001|","|ga=0001,0002|")),"DEVICE_CHANGED");
            byte[] now=PirParameters.tables(mc);
            if(!Arrays.equals(before,now)){
                check(Arrays.equals(test,now),"UNKNOWN_STATE");
                replace(mc,test,before);
            }
            byte[] confirmed=PirParameters.tables(mc);
            Files.write(folder.resolve("restored.tables"),confirmed,StandardOpenOption.CREATE_NEW);
            check(Arrays.equals(before,confirmed) && PirParameters.identify(mc).equals(id),"RESTORE_FAILED");
            log("RESTORE_VERIFIED");
            verifyTraffic(1,2,30);
        }
        log("ROUNDTRIP_PASS");
    }

    public static void main(String[] args) throws Exception {
        check(args.length==2 && Set.of("isolated-roundtrip","isolated-alias","replace","bindings").contains(args[0]),"invalid operation");
        try(var link=KitUsb.open(PirCycleTrial.TOOL);
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(3));
            listen(link);
            if(args[0].equals("isolated-roundtrip")) {roundtrip(mc,Path.of(args[1]));return;}
            if(args[0].equals("isolated-alias")) {PirTableUpdate.aliasTrial(mc,Path.of(args[1]));return;}
            String prefix=args[1];
            String id=PirParameters.identify(mc);
            check(PirParameters.identity(id).equals(Files.readString(Path.of(prefix+".expected")).trim()),"PROFILE_CHANGED");
            byte[] before=PirParameters.tables(mc);
            byte[] target=Files.readAllBytes(Path.of(prefix+".target.tables"));
            check(Arrays.equals(before,Files.readAllBytes(Path.of(prefix+".base.tables"))),"TABLES_CHANGED");
            boolean one=args[0].equals("replace");
            int idx=one?singleIndex(before,target):0;
            var oldImage=new PirTableUpdate.Image(before);
            var newImage=new PirTableUpdate.Image(target);
            PirTableUpdate.validate(oldImage,newImage);
            Files.write(Path.of(prefix+".backup.tables"),before,StandardOpenOption.CREATE_NEW);
            Files.writeString(Path.of(prefix+".backup.info"),id,StandardOpenOption.CREATE_NEW);
            check(PirParameters.identify(mc).equals(id),"STALE_PROFILE");
            if(one) replace(mc,before,target);
            else PirTableUpdate.download(mc,prefix,id,before,target);
            String finalId=PirParameters.identify(mc);
            check(finalId.startsWith(id.substring(0,id.indexOf("|ga=")))
                    && finalId.endsWith(id.substring(id.indexOf("|params="))),"POSTCHECK_FAILED");
            byte[] readback=PirParameters.tables(mc);
            check(Arrays.equals(target,readback),"TABLE_VERIFY_FAILED");
            Files.write(Path.of(prefix+".result.tables"),readback,StandardOpenOption.CREATE_NEW);
            Files.writeString(Path.of(prefix+".identity"),PirParameters.identity(finalId),StandardOpenOption.CREATE_NEW);
            int cycle=Integer.parseInt(id.substring(id.indexOf("|params=")+10,id.indexOf("|params=")+12),16);
            if(newImage.firstGroup>0 && newImage.firstGroup!=oldImage.firstGroup && (cycle==15 || cycle==30)
                    && (one ? word(target,idx*2)==newImage.firstGroup : true)) {
                log("LISTEN "+cycle);
                verifyTraffic(newImage.firstGroup,oldImage.firstGroup,cycle);
            }
            log("REPLACE_PASS");
        }
    }
}
