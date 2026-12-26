import tuwien.auto.calimero.IndividualAddress;

public class GvsCloseTest {
    static void reject(PirCommission.CloseConfirmation confirm,String reason){
        try{confirm.await(5);throw new AssertionError("accepted "+reason);}
        catch(IllegalStateException e){if(!e.getMessage().startsWith(reason))throw e;}
    }
    public static void main(String[] args)throws Exception{
        var target=new IndividualAddress(1,1,1);
        byte[] close={(byte)0x81};
        var missing=new PirCommission.CloseConfirmation(target);
        missing.accept(new IndividualAddress(1,1,2),close,true);
        missing.accept(target,new byte[]{(byte)0x80},true);
        missing.accept(target,new byte[]{(byte)0x81,0},true);
        reject(missing,"DISCONNECT_UNCONFIRMED");
        var negative=new PirCommission.CloseConfirmation(target);
        negative.accept(target,close,false);
        negative.accept(target,close,true);
        reject(negative,"DISCONNECT_NEGATIVE");
        var confirmed=new PirCommission.CloseConfirmation(target);
        confirmed.accept(target,close,true);
        confirmed.await(100);
        reject(new PirCommission.CloseConfirmation(target),"DISCONNECT_UNCONFIRMED");
        System.out.println("PASS GVS disconnect destination, frame, timeout, negative, positive and stale confirmation");
    }
}