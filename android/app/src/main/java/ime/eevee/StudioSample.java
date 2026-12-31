package ime.eevee;

/** Immutable once published. A slot replacement never mutates a running render. */
record StudioSample(int rate, float[] mono) {}
