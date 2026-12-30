package ime.eevee;

import java.io.IOException;
import java.math.BigDecimal;
import java.math.RoundingMode;

/** Tiny arithmetic grammar. A field contributes a number, never executable syntax. */
final class MiniMath {
    private final String expression;
    private final MiniState state;
    private int pos;

    private MiniMath(String expression, MiniState state) {
        this.expression = expression;
        this.state = state;
    }

    static void validate(String source) throws IOException {
        try { new MiniMath(source, null).evaluate(); }
        catch (IllegalArgumentException bad) { throw new IOException("公式支持数字、{变量}、括号和 + - * / %"); }
    }

    static String calculate(String source, MiniState state) {
        try {
            double value = new MiniMath(source, state).evaluate();
            if (!Double.isFinite(value) || Math.abs(value) > 1e12) return "超出范围";
            return BigDecimal.valueOf(value).setScale(5, RoundingMode.HALF_UP).stripTrailingZeros().toPlainString();
        } catch (IllegalArgumentException bad) { return "请检查数字"; }
    }

    private double evaluate() {
        double value = sum(0);
        if (pos != expression.length()) throw new IllegalArgumentException();
        return value;
    }

    private boolean take(char token) {
        while (pos < expression.length() && Character.isWhitespace(expression.charAt(pos))) pos++;
        if (pos >= expression.length() || expression.charAt(pos) != token) return false;
        pos++;
        return true;
    }

    private double sum(int depth) {
        double result = product(depth);
        while (true) {
            if (take('+')) result += product(depth);
            else if (take('-')) result -= product(depth);
            else return result;
        }
    }

    private double product(int depth) {
        double result = number(depth);
        while (true) {
            if (take('*')) result *= number(depth);
            else if (take('/')) result /= number(depth);
            else if (take('%')) result %= number(depth);
            else return result;
        }
    }

    private double number(int depth) {
        if (depth > 12) throw new IllegalArgumentException();
        double sign = take('-') ? -1 : 1;
        if (take('(')) {
            double val = sum(depth + 1);
            if (!take(')')) throw new IllegalArgumentException();
            return sign * val;
        }
        if (take('{')) {
            int end = expression.indexOf('}', pos);
            if (end < 0) throw new IllegalArgumentException();
            String key = expression.substring(pos, end);
            if (!key.matches("[a-zA-Z][a-zA-Z0-9_]{0,23}")) throw new IllegalArgumentException();
            pos = end + 1;
            if (state == null) return 1;
            String value = state.get(key).trim();
            if (value.isEmpty()) return 0;
            if (!value.matches("[+-]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)")) throw new IllegalArgumentException();
            return sign * Double.parseDouble(value);
        }
        int start = pos;
        while (pos < expression.length() && "0123456789.".indexOf(expression.charAt(pos)) >= 0) pos++;
        return sign * Double.parseDouble(expression.substring(start, pos));
    }
}
