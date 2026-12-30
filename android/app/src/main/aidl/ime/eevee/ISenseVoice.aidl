package ime.eevee;

// Each snapshot starts at offset zero. The final snapshot ends this binding's utterance.
interface ISenseVoice {
    const int CHUNK_SAMPLES = 12000;
    void accept(in float[] pcm, int offset, int totalSamples);
    String decode(boolean isFinal);
}
