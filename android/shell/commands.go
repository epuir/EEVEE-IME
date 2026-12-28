package main

import (
	"cmp"
	"context"
	"fmt"
	"io"
	"regexp"
	"runtime"
	"slices"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"
)

const toolLimit = 1 << 20

const toolHelp = `伊布本机 Shell
支持 Shell 变量、条件、循环，以及 echo、printf 等内建命令。
文本过滤器只读标准输入，请用管道传入文本，不支持文件路径。
  cat   sort [-rnu]   uniq [-c]   wc [-lwcm]
  grep [-ivnc] 正则表达式   head / tail [-n 行数]
  tr [-d] 字符集 [替换集]   cut [-d 分隔符] -f 字段
  seq [起点 [步长]] 终点   sleep 秒数   date [-u] [+格式]   uname [-m]
例子：printf '梨\n苹果\n梨\n' | sort | uniq -c
管道内各工具的输入、输出各限 1 MiB。最终显示最多 64 KiB。
`

type toolOutput struct {
	ctx       context.Context
	writer    io.Writer
	remaining int
	err       error
}

func (o *toolOutput) write(s string) bool {
	if o.err != nil {
		return false
	}
	if o.err = o.ctx.Err(); o.err != nil {
		return false
	}
	if len(s) > o.remaining {
		o.err = fmt.Errorf("输出超过 1 MiB")
		return false
	}
	n, err := io.WriteString(o.writer, s)
	o.remaining -= n
	if err == nil && n != len(s) {
		err = io.ErrShortWrite
	}
	o.err = err
	return err == nil
}

func runTool(ctx context.Context, args []string, in io.Reader, out, errOut io.Writer) int {
	if len(args) == 0 {
		return 0
	}
	o := &toolOutput{ctx: ctx, writer: out, remaining: toolLimit}
	name := args[0]
	budget := toolLimit
	for _, a := range args {
		budget -= len(a) + 1
		if budget < 0 {
			fmt.Fprintln(errOut, "命令参数超过 1 MiB")
			return 2
		}
	}
	status, err := o.run(name, args[1:], in)
	if ctx.Err() != nil {
		return 130
	}
	if err == nil {
		err = o.err
	}
	if err != nil {
		fmt.Fprintf(errOut, "%.80s: %v\n", name, err)
		return 2
	}
	if status == 127 {
		fmt.Fprintf(errOut, "%.80s: 不支持该命令，请输入 help 查看可用工具\n", name)
	}
	return status
}

// Short options may be grouped. A colon marks an option which takes a value.
var toolOptions = map[string]string{
	"cat": "", "sort": "rnu", "uniq": "c", "wc": "lwcm", "grep": "ivnc", "head": "n:", "tail": "n:",
	"tr": "d", "cut": "d:f:", "uname": "m", "date": "u", "help": "", "sleep": "",
}

func parseOptions(opts string, args []string) (map[byte]string, []string, error) {
	flags := make(map[byte]string)
	for len(args) > 0 && strings.HasPrefix(args[0], "-") && args[0] != "-" {
		arg := args[0]
		args = args[1:]
		if arg == "--" {
			break
		}
		for i := 1; i < len(arg); i++ {
			opt := arg[i]
			pos := strings.IndexByte(opts, opt)
			if pos < 0 || opt == ':' {
				return nil, nil, fmt.Errorf("不支持选项 -%c", opt)
			}
			flags[opt] = "1"
			if pos+1 < len(opts) && opts[pos+1] == ':' {
				if i+1 < len(arg) {
					flags[opt] = arg[i+1:]
				} else if len(args) > 0 {
					flags[opt] = args[0]
					args = args[1:]
				} else {
					return nil, nil, fmt.Errorf("选项 -%c 缺少参数", opt)
				}
				break
			}
		}
	}

	return flags, args, nil
}

func (o *toolOutput) run(name string, args []string, in io.Reader) (int, error) {
	if o.ctx.Err() != nil {
		return 130, nil
	}
	if name == "seq" {
		return 0, o.sequence(args)
	}
	opts, ok := toolOptions[name]
	if !ok {
		return 127, nil
	}
	flags, args, err := parseOptions(opts, args)
	if err != nil {
		return 2, err
	}
	has := func(b byte) bool { _, ok := flags[b]; return ok }
	usage := fmt.Errorf("参数无效，请输入 help 查看用法。文本工具只读标准输入")
	switch name {
	case "sleep":
		if len(args) != 1 {
			return 2, usage
		}
		d, err := time.ParseDuration(strings.TrimSuffix(args[0], "s") + "s")
		if err != nil || d < 0 {
			return 2, usage
		}
		timer := time.NewTimer(d)
		defer timer.Stop()
		select {
		case <-o.ctx.Done():
			return 130, nil
		case <-timer.C:
			return 0, nil
		}
	case "date":
		return 0, o.date(args, has('u'))
	case "grep":
		if len(args) != 1 || len(args[0]) > 4096 {
			return 2, usage
		}
	case "tr":
		if len(args) != 2 && !has('d') || len(args) != 1 && has('d') {
			return 2, usage
		}
	default:
		if len(args) != 0 && !(len(args) == 1 && args[0] == "-") {
			return 2, usage
		}
	}
	switch name {
	case "help":
		o.write(toolHelp)
		return 0, nil
	case "uname":
		result := "Linux"
		if has('m') {
			result = runtime.GOARCH
			switch result {
			case "amd64":
				result = "x86_64"
			case "arm64":
				result = "aarch64"
			}
		}
		o.write(result + "\n")
		return 0, nil
	}
	if in == nil {
		in = strings.NewReader("")
	}
	data, err := io.ReadAll(io.LimitReader(in, toolLimit+1))
	if err != nil {
		return 2, err
	}
	if len(data) > toolLimit {
		return 2, fmt.Errorf("输入超过 1 MiB")
	}
	text := string(data)
	switch name {
	case "cat":
		o.write(text)
	case "tr":
		return 0, o.translate(text, args)
	case "wc":
		values := []string{}
		if len(flags) == 0 || has('l') {
			values = append(values, strconv.Itoa(strings.Count(text, "\n")))
		}
		if len(flags) == 0 || has('w') {
			count := 0
			for range strings.FieldsSeq(text) {
				count++
			}
			values = append(values, strconv.Itoa(count))
		}
		if has('m') {
			values = append(values, strconv.Itoa(utf8.RuneCount(data)))
		}
		if len(flags) == 0 || has('c') {
			values = append(values, strconv.Itoa(len(data)))
		}
		o.write(strings.Join(values, " ") + "\n")
	case "head", "tail":
		n := 10
		if has('n') {
			n, err = strconv.Atoi(flags['n'])
			if err != nil || n < 0 {
				return 2, usage
			}
		}
		if n == 0 {
			return 0, nil
		}
		lines := strings.Count(strings.TrimSuffix(text, "\n"), "\n") + 1
		if n < lines {
			skip := n
			if name == "tail" {
				skip = lines - n
			}
			idx := 0
			for ; skip > 0; skip-- {
				idx += strings.IndexByte(text[idx:], '\n') + 1
			}
			if name == "head" {
				text = text[:idx]
			} else {
				text = text[idx:]
			}
		}
		o.write(text)
	case "cut":
		return 0, o.cut(text, flags)
	case "grep":
		pattern := args[0]
		if has('i') {
			pattern = "(?i)" + pattern
		}
		re, err := regexp.Compile(pattern)
		if err != nil {
			return 2, fmt.Errorf("正则表达式无效")
		}
		lineNo, hits := 0, 0
		for text != "" && o.ctx.Err() == nil {
			var line string
			line, text, _ = strings.Cut(text, "\n")
			lineNo++
			if re.MatchString(line) == has('v') {
				continue
			}
			hits++
			if has('c') {
				continue
			}
			if has('n') {
				line = strconv.Itoa(lineNo) + ":" + line
			}
			if !o.write(line + "\n") {
				break
			}
		}
		if has('c') {
			o.write(strconv.Itoa(hits) + "\n")
		}
		if hits == 0 {
			return 1, nil
		}
	case "sort", "uniq":
		if text == "" {
			return 0, nil
		}
		lines := strings.Split(strings.TrimSuffix(text, "\n"), "\n")
		numeric, unique, reverse := has('n'), has('u'), has('r')
		compare := func(a, b string) int {
			if numeric {
				if n := cmp.Compare(numericValue(a), numericValue(b)); n != 0 || unique {
					return n
				}
			}
			return strings.Compare(a, b)
		}
		if name == "sort" {
			slices.SortStableFunc(lines, func(a, b string) int {
				if reverse {
					return compare(b, a)
				}
				return compare(a, b)
			})
		}
		for i := 0; i < len(lines); {
			j := i + 1
			if name == "uniq" || unique {
				for j < len(lines) && compare(lines[j], lines[i]) == 0 {
					j++
				}
			}
			line := lines[i]
			if has('c') {
				line = fmt.Sprintf("%7d %s", j-i, line)
			}
			if !o.write(line + "\n") {
				break
			}
			i = j
		}
	}
	return 0, nil
}

func numericValue(s string) float64 {
	s = strings.TrimLeft(s, " \t")
	end := 0
	if len(s) > 0 && (s[0] == '-' || s[0] == '+') {
		end++
	}
	dot := false
	for ; end < len(s); end++ {
		if s[end] == '.' && !dot {
			dot = true
			continue
		}
		if s[end] < '0' || s[end] > '9' {
			break
		}
	}
	n, _ := strconv.ParseFloat(s[:end], 64)
	return n
}

func (o *toolOutput) sequence(args []string) error {
	usage := fmt.Errorf("用法为 seq [起点 [步长]] 终点，参数须为整数且步长非零")
	if len(args) < 1 || len(args) > 3 {
		return usage
	}
	nums := [3]int64{1, 1, 0}
	for i, s := range args {
		n, err := strconv.ParseInt(s, 10, 64)
		if err != nil {
			return usage
		}
		if i == len(args)-1 {
			i = 2
		}
		nums[i] = n
	}
	step, last := nums[1], nums[2]
	if step == 0 {
		return usage
	}
	for n := nums[0]; (step > 0 && n <= last) || (step < 0 && n >= last); n += step {
		if !o.write(strconv.FormatInt(n, 10) + "\n") {
			break
		}
		if step > 0 && n+step < n || step < 0 && n+step > n {
			break
		}
	}
	return nil
}

func (o *toolOutput) date(args []string, utc bool) error {
	now := time.Now()
	if utc {
		now = now.UTC()
	}
	if len(args) == 0 {
		o.write(now.Format("Mon Jan _2 15:04:05 MST 2006\n"))
		return nil
	}
	if len(args) != 1 || !strings.HasPrefix(args[0], "+") || len(args[0]) > 1024 {
		return fmt.Errorf("用法为 date [-u] [+格式]")
	}
	fmtstr := args[0][1:]
	layouts := map[byte]string{'Y': "2006", 'm': "01", 'd': "02", 'H': "15", 'M': "04", 'S': "05", 'F': "2006-01-02", 'T': "15:04:05", 'z': "-0700", 'Z': "MST"}
	var result strings.Builder
	for i := 0; i < len(fmtstr); i++ {
		if fmtstr[i] != '%' {
			result.WriteByte(fmtstr[i])
			continue
		}
		i++
		if i == len(fmtstr) {
			return fmt.Errorf("日期格式不完整")
		}
		switch fmtstr[i] {
		case '%':
			result.WriteByte('%')
		case 's':
			result.WriteString(strconv.FormatInt(now.Unix(), 10))
		default:
			layout, ok := layouts[fmtstr[i]]
			if !ok {
				return fmt.Errorf("不支持的日期格式")
			}
			result.WriteString(now.Format(layout))
		}
	}
	o.write(result.String() + "\n")
	return nil
}

func trSet(s string) ([]rune, error) {
	if len(s) > 16384 {
		return nil, fmt.Errorf("字符集过长")
	}
	s = strings.NewReplacer(`\n`, "\n", `\t`, "\t", `\r`, "\r", "[:lower:]", "a-z", "[:upper:]", "A-Z", "[:digit:]", "0-9").Replace(s)
	src := []rune(s)
	var set []rune
	for i := 0; i < len(src); i++ {
		lo, hi := src[i], src[i]
		if i+2 < len(src) && src[i+1] == '-' {
			hi = src[i+2]
			i += 2
		}
		if hi < lo || int(hi-lo)+len(set) >= 4096 {
			return nil, fmt.Errorf("字符集范围无效或过长")
		}
		for r := lo; r <= hi; r++ {
			set = append(set, r)
		}
	}
	if len(set) == 0 {
		return nil, fmt.Errorf("字符集不能为空")
	}
	return set, nil
}

func (o *toolOutput) translate(text string, args []string) error {
	from, err := trSet(args[0])
	if err != nil {
		return err
	}
	var to []rune
	if len(args) > 1 {
		to, err = trSet(args[1])
		if err != nil {
			return err
		}
	}
	indexes := map[rune]int{}
	for i, r := range from {
		indexes[r] = i
	}
	var b strings.Builder
	for _, r := range text {
		if i, hit := indexes[r]; hit {
			if len(to) == 0 {
				continue
			}
			if i >= len(to) {
				i = len(to) - 1
			}
			r = to[i]
		}
		b.WriteRune(r)
		if b.Len() > toolLimit {
			return fmt.Errorf("输出超过 1 MiB")
		}
	}
	o.write(b.String())
	return nil
}

func (o *toolOutput) cut(text string, flags map[byte]string) error {
	delim, ok := flags['d']
	if !ok {
		delim = "\t"
	}
	usage := fmt.Errorf("用法为 cut [-d 分隔符] -f 1,3-5")
	if utf8.RuneCountInString(delim) != 1 || len(flags['f']) > 512 {
		return usage
	}
	selected := make([]bool, len(text)+2)
	for _, field := range strings.Split(flags['f'], ",") {
		a, b, span := strings.Cut(field, "-")
		if !span {
			b = a
		}
		if a == "" && b == "" {
			return usage
		}
		if a == "" {
			a = "1"
		}
		if b == "" {
			b = strconv.Itoa(toolLimit + 1)
		}
		start, e1 := strconv.Atoi(a)
		end, e2 := strconv.Atoi(b)
		if e1 != nil || e2 != nil || start < 1 || end < start {
			return usage
		}
		for i := start; i <= end && i < len(selected); i++ {
			selected[i] = true
		}
	}
	for text != "" && o.ctx.Err() == nil {
		var line string
		line, text, _ = strings.Cut(text, "\n")
		if !strings.Contains(line, delim) {
			if !o.write(line + "\n") {
				break
			}
			continue
		}
		var b strings.Builder
		first := true
		for i := 1; ; i++ {
			field, rest, more := strings.Cut(line, delim)
			if selected[i] {
				if !first {
					b.WriteString(delim)
				}
				first = false
				b.WriteString(field)
			}
			if !more {
				break
			}
			line = rest
		}
		if !o.write(b.String() + "\n") {
			break
		}
	}
	return nil
}
