import tuwien.auto.calimero.IndividualAddress;

public class KnxAddressTest {
    static IndividualAddress old=new IndividualAddress(1,1,1),next=new IndividualAddress(1,1,2),tool=new IndividualAddress(1,0,65);
    static class Fake implements KnxAddressTask.Line {
        int mode, writes, detects;
        Fake(int mode){this.mode=mode;}
        public IndividualAddress[] programming() {
            detects++;
            if(mode==1) return new IndividualAddress[0];
            if(mode==2 || (mode==7 && detects==2)) return new IndividualAddress[] {old,next};
            return new IndividualAddress[]{old};
        }
        public boolean occupied(IndividualAddress address) {
            if(address.equals(old)) return mode==6 || writes==0;
            return mode==3 || writes>0;
        }
        public String identity(IndividualAddress address) {return mode==4 || (mode==5 && writes>0)?"different":"same"; }
        public void set(IndividualAddress address) {if(!address.equals(next)) throw new AssertionError();writes++;}
    }
    public static void main(String[] args) throws Exception {
        Fake normal=new Fake(0);
        if(!KnxAddressTask.perform(normal,tool,old,next,null).equals("CHECKED|same") || normal.writes>0)throw new AssertionError();
        if(!KnxAddressTask.perform(normal,tool,old,next,"same").equals("CONFIRMED|1.1.2") || normal.writes!=1)throw new AssertionError();
        for(int mode=1;mode<=8;mode++){
            Fake f=new Fake(mode);
            try{KnxAddressTask.perform(f,tool,old,mode==8?tool:next,"same");throw new AssertionError(mode);}
            catch(IllegalStateException expected){if(f.writes!=((mode==5 || mode==6)?1:0)) throw new AssertionError(mode);}
        }
        System.out.println("KNX_ADDRESS=PASS (simulated)");
    }
}
