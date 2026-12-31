package ime.eevee;

import java.io.IOException;

/** Only an explicit model length stop. Never carries raw transport data or private reasoning. */
final class GenerationCut extends IOException {
    final String partial;

    GenerationCut(String partial) {
        super("模型达到输出或上下文上限，回复已截断。可调整输出预算或缩短上下文。");
        this.partial = partial;
    }
}
