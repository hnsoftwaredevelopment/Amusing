<?php
// CLI only. Load the four display traits, never WordPress or its settings.
if (PHP_SAPI !== 'cli' || !extension_loaded('gd')) exit(2);
foreach (['group', 'participants', 'planning', 'enrollments'] as $name) {
    require $argv[1].'/'.$name.'.php';
}
function get_option($key) { return ['groupurl' => '/koor/[id]']; }
function stripslashes_deep($value) { return $value; }
function is_wp_error($value) { return false; }
function check_page($html, ...$expected) {
    foreach ($expected as $part) {
        if (!str_contains($html, $part)) throw new RuntimeException("Missing: ".$part);
    }
    if (str_contains($html, 'example.invalid') || str_contains($html, 'mailto:') ||
        str_contains($html, 'Geheim')) throw new RuntimeException('Unexpected public content');
}
class ReferencePages {
    use WP_Amusing_Hengelo_Group, WP_Amusing_Hengelo_Participants,
        WP_Amusing_Hengelo_Planning, WP_Amusing_Hengelo_Enrollments;
    function __construct(private object $data) {}
    private function get($route) { return $this->data->$route; }
    // Candidate handling for optional data. Keep it outside the reference plugin.
    private function optionalFields(object $group): string {
        $html = '';
        if ($group->website !== '' && filter_var($group->website, FILTER_VALIDATE_URL)
            && in_array(parse_url($group->website, PHP_URL_SCHEME), ['http', 'https'], true)) {
            $url = htmlspecialchars($group->website, ENT_QUOTES, 'UTF-8');
            $html .= '<a href="'.$url.'">'.$url.'</a>';
        }
        if (is_string($group->photo) && $group->photo !== '') {
            $bytes = base64_decode($group->photo, true);
            if ($bytes !== false && $bytes !== '' && ($image = @imagecreatefromstring($bytes)) !== false) {
                ob_start();
                imagepng($image);
                $html .= '<img alt="" src="data:image/png;base64,'.base64_encode(ob_get_clean()).'">';
            }
        }
        return $html;
    }

    function run() {
        $_REQUEST = ['group' => 7];
        check_page($this->page_group('[group][name][city][genre][website][photo][description][/group]'),
            'Akkoord', 'Hengelo', 'Pop', 'https://example.org/koor', 'data:image/png;base64,');
        check_page($this->table_enrollments('[count-enrollments] [enrollments]'), '2 ', '/koor/7', 'Zang');
        check_page($this->table_enrollments('[zero]Leeg[/zero]', '2027'), 'Leeg');
        check_page($this->table_participants('[year] [participants]', 'previous'), '2025', '/koor/7');
        foreach (['time', 'group', 'podium'] as $by) {
            $_REQUEST['by'] = $by;
            check_page($this->table_planning('[year] [planning]', 'previous'), '2025', '12:00', 'Markt');
        }
        check_page($this->optionalFields($this->get('group/7')), 'https://example.org/koor', 'data:image/png');
        $empty = $this->get('group/8');
        if ($this->optionalFields($empty) !== '') throw new RuntimeException('Unexpected link or photo');
        $broken = clone $empty;
        $broken->photo = base64_encode('not an image');
        if ($this->optionalFields($broken) !== '') throw new RuntimeException('Invalid photo rendered');
        $year = substr($this->get('festival/next')->date, 0, 4);
        $html = $this->get('festival/planning/next')
            ? $this->table_planning('[year] [planning]')
            : $year.' Later';
        check_page($html, '2026 Later');
    }
}
(new ReferencePages(json_decode(stream_get_contents(STDIN), false, 512, JSON_THROW_ON_ERROR)))->run();
echo 'OK';
