package rt4;
import java.nio.file.*;
import java.lang.reflect.*;
import java.io.*;

public final class Reference {
    static byte[] data(int index, int id) throws Exception {
        return Files.readAllBytes(Paths.get(index + "-" + id));
    }

    static Field field(Class<?> type, String name) throws Exception {
        Field f = type.getDeclaredField(name);
        f.setAccessible(true);
        return f;
    }

    public static void main(String[] args) throws Exception {
        AudioChannel.init(false);
        Method setup = VorbisSound.class.getDeclaredMethod("decodeCodebooks", byte[].class);
        setup.setAccessible(true);
        setup.invoke(null, (Object)data(14, 0));
        for (String file : args) {
            int id = Integer.parseInt(file);
            if (id < 0) {
                byte[] samples = new SynthSound(new Buffer(data(4, -id))).toPcmSound().samples;
                Files.write(Paths.get("ref" + id), samples);
                continue;
            }
            Song song = new Song(new Buffer(data(6, id)));
            MidiPcmStream player = new MidiPcmStream();
            player.init();
            HashTable patches = (HashTable)field(MidiPcmStream.class, "instrumentCache").get(player);
            song.createPrograms();
            for (ByteArrayNode node = (ByteArrayNode)song.programs.head(); node != null;
                    node = (ByteArrayNode)song.programs.next()) {
                int patch = (int)node.key;
                MidiInstrument instrument = new MidiInstrument(data(15, patch));
                int[] lookup = (int[])field(MidiInstrument.class, "soundLookup").get(instrument);
                for (int k=0; k<128; k++) {
                    int sample = lookup[k]-1;
                    if (sample < 0 || node.value[k] == 0) continue;
                    PcmSound sound = (sample&1)==0 ?
                        new SynthSound(new Buffer(data(4, sample>>2))).toPcmSound() :
                        new VorbisSound(data(14, sample>>2)).toPcmSound(null);
                    instrument.sounds[k] = sound;
                    Files.write(Paths.get("sample" + sample), sound.samples);
                }
                patches.put(instrument, patch);
            }
            player.playSong(false, song);
            int[] out = new int[22050*30];
            for (int i=0; i<out.length; i+=256) player.read(out,i,Math.min(256,out.length-i));
            try (DataOutputStream stream = new DataOutputStream(new BufferedOutputStream(new FileOutputStream("ref"+id)))) {
                for (int value : out) stream.writeInt(value);
            }
        }
    }
}
